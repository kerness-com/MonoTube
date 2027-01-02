use reqwest::{
    blocking::Client,
    header::{AUTHORIZATION, COOKIE, HeaderValue},
    redirect::Policy,
};
use serde_json::{Value, json};
use sha1::{Digest, Sha1};
use std::{
    collections::HashSet,
    time::{Duration, SystemTime, UNIX_EPOCH},
};

const ORIGIN: &str = "https://www.youtube.com";

#[repr(i32)]
#[derive(Debug, PartialEq)]
pub enum Failure {
    Invalid = -1,
    Network = -2,
    SignedOut = -3,
    Format = -4,
    TooFew = -5,
    Refused = -6,
    Subscriptions = -7,
}

fn config(html: &str) -> Result<Value, Failure> {
    html.split("ytcfg.set(")
        .skip(1)
        .find_map(|s| {
            serde_json::Deserializer::from_str(s)
                .into_iter::<Value>()
                .next()?
                .ok()
                .filter(|v| v["INNERTUBE_CLIENT_VERSION"].is_string())
        })
        .ok_or(Failure::Format)
}

fn collect(v: &Value, videos: &mut HashSet<String>) {
    match v {
        Value::Array(items) => items.iter().for_each(|item| collect(item, videos)),
        Value::Object(map) => {
            if map.keys().any(|k| {
                matches!(
                    k.as_str(),
                    "adSlotRenderer"
                        | "promotedSparklesWebRenderer"
                        | "reelShelfRenderer"
                        | "richShelfRenderer"
                        | "shortsLockupViewModel"
                        | "promotedVideoRenderer"
                )
            }) {
                return;
            }
            let candidate = if let Some(video) = map.get("videoRenderer") {
                if video
                    .pointer("/navigationEndpoint/commandMetadata/webCommandMetadata/url")
                    .and_then(Value::as_str)
                    .is_some_and(|u| u.starts_with("/shorts/"))
                    || video["thumbnailOverlays"].as_array().is_some_and(|a| {
                        a.iter()
                            .any(|o| o["thumbnailOverlayTimeStatusRenderer"]["style"] == "SHORTS")
                    })
                {
                    return;
                }
                Some(&video["videoId"])
            } else if let Some(lockup) = map.get("lockupViewModel") {
                if lockup["contentType"] != "LOCKUP_CONTENT_TYPE_VIDEO" ||
                    lockup["rendererContext"]["commandContext"]["onTap"]["innertubeCommand"]["reelWatchEndpoint"].is_object() {
                    return;
                }
                Some(&lockup["contentId"])
            } else {
                None
            };
            if let Some(id) = candidate {
                if let Some(id) = id.as_str().filter(|s| {
                    s.len() == 11
                        && s.bytes()
                            .all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
                }) {
                    videos.insert(id.to_owned());
                }
            } else {
                map.values().for_each(|item| collect(item, videos));
            }
        }
        _ => (),
    }
}

fn checked(
    response: reqwest::Result<reqwest::blocking::Response>,
) -> Result<reqwest::blocking::Response, Failure> {
    let response = response.map_err(|_| Failure::Network)?;
    match response.status().as_u16() {
        200 => Ok(response),
        401 => Err(Failure::SignedOut),
        403 | 429 | 300..=399 => Err(Failure::Refused),
        _ => Err(Failure::Network),
    }
}

// Cache only the small bootstrap subset in process memory. No cookie jar or response bodies.
struct Bootstrap {
    fingerprint: [u8; 20],
    fetched: std::time::Instant,
    data: Value,
}
static BOOTSTRAP: std::sync::Mutex<Option<Bootstrap>> = std::sync::Mutex::new(None);

struct Api<'a> {
    client: Client,
    jar: HeaderValue,
    session_key: &'a str,
    cfg: Value,
}
impl<'a> Api<'a> {
    fn connect(cookies: &'a str) -> Result<Self, Failure> {
        let session_key = ["SAPISID=", "__Secure-3PAPISID=", "__Secure-1PAPISID="]
            .iter()
            .find_map(|name| cookies.split("; ").find_map(|s| s.strip_prefix(name)))
            .filter(|key| !key.is_empty())
            .ok_or(Failure::Invalid)?;
        let mut jar = HeaderValue::from_str(cookies).map_err(|_| Failure::Invalid)?;
        jar.set_sensitive(true);
        let client = Client::builder()
            .redirect(Policy::none())
            .timeout(Duration::from_secs(25))
            .build()
            .map_err(|_| Failure::Network)?;
        let fingerprint = Sha1::digest(cookies.as_bytes()).into();
        let mut cache = BOOTSTRAP.lock().map_err(|_| Failure::Network)?;
        let cfg = if let Some(prev) = cache.as_ref().filter(|b| {
            b.fingerprint == fingerprint && b.fetched.elapsed() < Duration::from_secs(300)
        }) {
            prev.data.clone()
        } else {
            let html = checked(client.get(ORIGIN).header(COOKIE, jar.clone()).send())?
                .text()
                .map_err(|_| Failure::Network)?;
            let cfg = config(&html)?;
            if cfg["LOGGED_IN"] == false {
                return Err(Failure::SignedOut);
            }
            let data = json!({"INNERTUBE_CLIENT_VERSION":cfg["INNERTUBE_CLIENT_VERSION"],"VISITOR_DATA":cfg["VISITOR_DATA"],"LOGGED_IN":cfg["LOGGED_IN"]});
            *cache = Some(Bootstrap {
                fingerprint,
                fetched: std::time::Instant::now(),
                data: data.clone(),
            });
            data
        };
        Ok(Self {
            client,
            jar,
            session_key,
            cfg,
        })
    }

    fn post(&self, endpoint: &str, mut body: Value) -> Result<Value, Failure> {
        let version = self.cfg["INNERTUBE_CLIENT_VERSION"]
            .as_str()
            .ok_or(Failure::Format)?;
        let now = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map_err(|_| Failure::Invalid)?
            .as_secs();
        let digest = Sha1::digest(format!("{now} {} {ORIGIN}", self.session_key).as_bytes());
        let mut header = HeaderValue::from_str(&format!("SAPISIDHASH {now}_{digest:x}"))
            .map_err(|_| Failure::Invalid)?;
        header.set_sensitive(true);
        body["context"] = json!({"client":{"clientName":"WEB","clientVersion":version,"hl":"ru"}});
        if let Some(visitor) = self.cfg["VISITOR_DATA"].as_str() {
            body["context"]["client"]["visitorData"] = json!(visitor);
        }
        let response: Value = checked(
            self.client
                .post(format!("{ORIGIN}/youtubei/v1/{endpoint}?prettyPrint=false"))
                .header(COOKIE, self.jar.clone())
                .header(AUTHORIZATION, header)
                .header("Origin", ORIGIN)
                .header("X-Origin", ORIGIN)
                .header("X-YouTube-Client-Name", "1")
                .header("X-YouTube-Client-Version", version)
                .json(&body)
                .send(),
        )?
        .json()
        .map_err(|_| Failure::Format)?;
        let signed_out = &response["responseContext"]["mainAppWebResponseContext"]["loggedOut"];
        if signed_out == true {
            return Err(Failure::SignedOut);
        }
        if signed_out != false && self.cfg["LOGGED_IN"] != true {
            return Err(Failure::Format);
        }
        if response.get("error").is_some() {
            return Err(Failure::Refused);
        }
        Ok(response)
    }
}

mod catalog;

fn playback_url(raw: &str) -> Result<reqwest::Url, Failure> {
    let url = reqwest::Url::parse(raw).map_err(|_| Failure::Invalid)?;
    if url.scheme() != "https"
        || !matches!(url.host_str(), Some("www.youtube.com" | "s.youtube.com"))
        || url.port().is_some()
        || !url.username().is_empty()
        || url.password().is_some()
        || !matches!(url.path(), "/api/stats/playback" | "/api/stats/watchtime")
    {
        return Err(Failure::Invalid);
    }
    Ok(url)
}

// The two URLs belong to one player response and one authenticated session.
type Tracking = ([u8; 20], Value, bool);
static TRACKING: std::sync::Mutex<Option<Tracking>> = std::sync::Mutex::new(None);

fn watched(api: &Api<'_>, id: &str, input: &Value) -> Result<Value, Failure> {
    let start = input["start"].as_f64().ok_or(Failure::Invalid)?;
    let end = input["end"].as_f64().ok_or(Failure::Invalid)?;
    let nonce = input["nonce"].as_str().ok_or(Failure::Invalid)?;
    if start < 0.0
        || end <= start
        || nonce.len() != 16
        || !nonce
            .bytes()
            .all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-')
    {
        return Err(Failure::Invalid);
    }
    let session: [u8; 20] = Sha1::digest([api.jar.as_bytes(), id.as_bytes(), nonce.as_bytes()].concat()).into();
    let mut cache = TRACKING.lock().map_err(|_| Failure::Network)?;
    if cache.as_ref().map(|t| t.0) != Some(session) {
        let response = api.post("player", json!({"videoId":id}))?;
        if response["playabilityStatus"]["status"] != "OK" {
            return Ok(json!({"trackingStage":"player","trackingStatus":0}));
        }
        *cache = Some((session, response, false));
    }
    let (_, response, sent) = cache.as_mut().ok_or(Failure::Format)?;
    let mut result = json!({});
    // Report only the continuous interval actually observed in mpv, excluding seeks.
    for key in ["videostatsPlaybackUrl", "videostatsWatchtimeUrl"] {
        let playback = key == "videostatsPlaybackUrl";
        if playback && *sent { continue; }
        let raw = response["playbackTracking"][key]["baseUrl"]
            .as_str()
            .ok_or(Failure::Format)?;
        let mut url = playback_url(raw)?;
        let query: Vec<_> = url
            .query_pairs()
            .filter(|(k, _)| !matches!(k.as_ref(), "ver" | "cpn" | "el" | "cmt" | "st" | "et"))
            .map(|(k, v)| (k.into_owned(), v.into_owned()))
            .collect();
        url.query_pairs_mut()
            .clear()
            .extend_pairs(query)
            .append_pair("ver", "2")
            .append_pair("cpn", nonce)
            .append_pair("el", "detailpage")
            .append_pair("cmt", &end.to_string());
        if key == "videostatsWatchtimeUrl" {
            url.query_pairs_mut()
                .append_pair("st", &start.to_string())
                .append_pair("et", &end.to_string());
        }
        let status = api
            .client
            .get(url)
            .header(COOKIE, api.jar.clone())
            .header("Origin", ORIGIN)
            .send()
            .map_err(|_| Failure::Network)?
            .status();
        result["trackingStage"] = json!(if playback { "playback" } else { "watchtime" });
        result["trackingStatus"] = json!(status.as_u16());
        if !status.is_success() { *cache = None; return Ok(result); }
        if playback {
            *sent = true;
            result["playbackStatus"] = json!(status.as_u16());
        }
    }
    Ok(result)
}

pub fn request(cookies: &str, input: &Value) -> Result<Value, Failure> {
    let kind = input["kind"].as_str().ok_or(Failure::Invalid)?;
    let id = input["id"].as_str().unwrap_or_default();
    let cursor = input["continuation"].as_str().unwrap_or_default();
    let (endpoint, mut body) = match kind {
        "writeComment" | "replyComment" | "likeComment" => {
            let action = input["action"].as_str().filter(|v| !v.is_empty() && v.len() < 16384)
                .ok_or(Failure::Invalid)?;
            let content = input["content"].as_str().unwrap_or("").trim();
            if kind != "likeComment" && (content.is_empty() || content.chars().count() > 10000) {
                return Err(Failure::Invalid);
            }
            let (path, data) = match kind {
                "writeComment" => ("comment/create_comment", json!({
                    "createCommentParams":action, "commentText":content
                })),
                "replyComment" => ("comment/create_comment_reply", json!({
                    "createReplyParams":action, "commentText":content
                })),
                _ => ("comment/perform_comment_action", json!({"actions":[action]})),
            };
            let response = Api::connect(cookies)?.post(path, data)?;
            if response.get("error").is_some() || response["status"].as_str().is_some_and(|s| s != "STATUS_SUCCEEDED")
                || !(response["actions"].is_array() || response["actionResults"].is_array()
                    || response["frameworkUpdates"].is_object() || response["status"] == "STATUS_SUCCEEDED") {
                return Err(Failure::Refused);
            }
            return Ok(json!({"items":[]}));
        }
        "like" | "dislike" | "saveLater" | "playlistAdd" | "subscribe" | "unsubscribe" | "removeLater" | "removeLike" => {
            let (path, payload) = match kind {
                "unsubscribe" if id.starts_with("UC") && id.len() == 24 =>
                    ("subscription/unsubscribe", json!({"channelIds":[id]})),
                "removeLater" if id.len() == 11 => ("browse/edit_playlist", json!({
                    "playlistId":"WL", "actions":[{"action":"ACTION_REMOVE_VIDEO_BY_VIDEO_ID","removedVideoId":id}]
                })),
                "removeLike" if id.len() == 11 => ("like/removelike", json!({"target":{"videoId":id}})),
                "subscribe" if id.starts_with("UC") && id.len() == 24 =>
                    ("subscription/subscribe", json!({"channelIds":[id]})),
                "playlistAdd" if id.len() == 11 => {
                    let list = input["playlist"].as_str().filter(|s| !s.is_empty() && s.len() <= 100
                        && s.bytes().all(|b| b.is_ascii_alphanumeric() || matches!(b, b'_' | b'-')))
                        .ok_or(Failure::Invalid)?;
                    ("browse/edit_playlist", json!({
                        "playlistId":list, "actions":[{"action":"ACTION_ADD_VIDEO","addedVideoId":id}]
                    }))
                }
                "saveLater" if id.len() == 11 => ("browse/edit_playlist", json!({
                    "playlistId":"WL", "actions":[{"action":"ACTION_ADD_VIDEO","addedVideoId":id}]
                })),
                "like" | "dislike" if id.len() == 11 => (
                    if kind == "like" { "like/like" } else { "like/dislike" },
                    json!({"target":{"videoId":id}}),
                ),
                _ => return Err(Failure::Invalid),
            };
            let response = Api::connect(cookies)?.post(path, payload)?;
            if response["status"].as_str().is_some_and(|s| s != "STATUS_SUCCEEDED") {
                return Err(Failure::Refused);
            }
            return Ok(json!({"items":[]}));
        }
        "profile" => ("account/account_menu", json!({})),
        "watched"
            if id.len() == 11
                && id
                    .bytes()
                    .all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-') =>
        {
            return watched(&Api::connect(cookies)?, id, input);
        }
        "search" if !id.is_empty() => ("search", json!({"query":id})),
        "video" | "comments" if id.len() == 11 => ("next", json!({"videoId":id})),
        _ => {
            let key = match kind {
                "home" => "FEwhat_to_watch",
                "subscriptions" => "FEsubscriptions",
                "history" => "FEhistory",
                "liked" => "VLLL",
                "later" => "VLWL",
                "playlists" => "FEplaylist_aggregation",
                "playlist" if !id.is_empty() => &format!("VL{id}"),
                "channel" if id.starts_with("UC") => id,
                _ => return Err(Failure::Invalid),
            };
            ("browse", json!({"browseId":key}))
        }
    };
    if !cursor.is_empty() {
        body = json!({"continuation":cursor});
    }
    let api = Api::connect(cookies)?;
    let response = api.post(endpoint, body)?;
    catalog::parse(kind, &response)
}

pub fn probe(cookies: &str) -> Result<i32, Failure> {
    let api = Api::connect(cookies)?;
    let browse = |id: &str| -> Result<Value, Failure> {
        let response = api.post("browse", json!({"browseId":id}))?;
        if !response["contents"].is_object() {
            return Err(Failure::Format);
        }
        Ok(response)
    };
    let home = browse("FEwhat_to_watch")?;
    let mut ids = HashSet::new();
    collect(&home["contents"], &mut ids);
    if ids.len() < 10 {
        return Err(Failure::TooFew);
    }
    let subscriptions = browse("FEsubscriptions")?;
    let tabs = subscriptions["contents"]["twoColumnBrowseResultsRenderer"]["tabs"]
        .as_array()
        .ok_or(Failure::Subscriptions)?;
    let tab = tabs
        .iter()
        .map(|t| &t["tabRenderer"])
        .find(|t| t["selected"] == true && t["content"].is_object())
        .ok_or(Failure::Subscriptions)?;
    ids.clear();
    collect(&tab["content"], &mut ids);
    if ids.is_empty() && !tab["content"].to_string().contains("messageRenderer") {
        return Err(Failure::Subscriptions);
    }
    Ok(ids.len() as i32)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn stats_can_only_go_to_youtube() {
        assert!(playback_url("https://www.youtube.com/api/stats/playback").is_ok());
        for url in [
            "http://www.youtube.com/api/stats/playback",
            "https://www.youtube.com:1234/api/stats/playback",
            "https://www.youtube.com.example.org/api/stats/playback",
            "https://www.youtube.com/other",
        ] {
            assert!(playback_url(url).is_err());
        }
    }

    #[test]
    fn accepts_config_with_other_scripts() {
        let data = config(r#"ytcfg.set({});ytcfg.set({"INNERTUBE_CLIENT_VERSION":"1"});</script>"#)
            .unwrap();
        assert_eq!(data["INNERTUBE_CLIENT_VERSION"], "1");
        assert!(config("no config").is_err());
    }

    #[test]
    fn ignores_ads_shorts_duplicates_and_non_video_cards() {
        let video = json!({"videoRenderer":{"videoId":"abcdefghijk"}});
        let input = json!([video,video,{"adSlotRenderer":{"videoRenderer":{"videoId":"01234567890"}}},
            {"videoRenderer":{"videoId":"shorts00001","navigationEndpoint":{"commandMetadata":{"webCommandMetadata":{"url":"/shorts/shorts00001"}}}}},
            {"lockupViewModel":{"contentType":"LOCKUP_CONTENT_TYPE_PLAYLIST","contentId":"playlist001"}},
            {"lockupViewModel":{"contentType":"LOCKUP_CONTENT_TYPE_VIDEO","contentId":"normal00001"}}]);
        let mut ids = HashSet::new();
        collect(&input, &mut ids);
        assert_eq!(
            ids,
            HashSet::from(["abcdefghijk".to_owned(), "normal00001".to_owned()])
        );
    }

    #[test]
    fn rejects_invalid_input_before_network() {
        assert_eq!(probe(""), Err(Failure::Invalid));
        assert_eq!(probe("SAPISID=x\n"), Err(Failure::Invalid));
    }
}
