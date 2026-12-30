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

pub fn probe(cookies: &str) -> Result<i32, Failure> {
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
    let html = checked(client.get(ORIGIN).header(COOKIE, jar.clone()).send())?
        .text()
        .map_err(|_| Failure::Network)?;
    let cfg = config(&html)?;
    if cfg["LOGGED_IN"] == false {
        return Err(Failure::SignedOut);
    }
    let version = cfg["INNERTUBE_CLIENT_VERSION"]
        .as_str()
        .ok_or(Failure::Format)?;
    let browse = |id: &str| -> Result<Value, Failure> {
        let now = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map_err(|_| Failure::Invalid)?
            .as_secs();
        let digest = Sha1::digest(format!("{now} {session_key} {ORIGIN}").as_bytes());
        let mut header = HeaderValue::from_str(&format!("SAPISIDHASH {now}_{digest:x}"))
            .map_err(|_| Failure::Invalid)?;
        header.set_sensitive(true);
        let mut body = json!({"context":{"client":{"clientName":"WEB","clientVersion":version}},"browseId":id});
        if let Some(visitor) = cfg["VISITOR_DATA"].as_str() {
            body["context"]["client"]["visitorData"] = json!(visitor);
        }
        let response: Value = checked(
            client
                .post(format!("{ORIGIN}/youtubei/v1/browse?prettyPrint=false"))
                .header(COOKIE, jar.clone())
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
        if signed_out != false && cfg["LOGGED_IN"] != true {
            return Err(Failure::Format);
        }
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
