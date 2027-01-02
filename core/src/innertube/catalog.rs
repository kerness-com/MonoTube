use super::{Failure, HashSet, Value, json};

fn text(v: &Value) -> String {
    if let Some(s) = v
        .as_str()
        .or_else(|| v["simpleText"].as_str())
        .or_else(|| v["content"].as_str())
    {
        return s.trim().to_owned();
    }
    v["runs"]
        .as_array()
        .into_iter()
        .flatten()
        .filter_map(|r| r["text"].as_str())
        .collect::<String>()
        .trim()
        .to_owned()
}

fn find<'a>(v: &'a Value, key: &str) -> Option<&'a Value> {
    match v {
        Value::Object(m) => m.get(key).or_else(|| m.values().find_map(|x| find(x, key))),
        Value::Array(a) => a.iter().find_map(|x| find(x, key)),
        _ => None,
    }
}

fn first<'a>(v: &'a Value, keys: &[&str]) -> &'a Value {
    keys.iter()
        .find_map(|key| find(v, key))
        .unwrap_or(&Value::Null)
}

fn image(v: &Value) -> String {
    let images = first(v, &["sources", "thumbnails"]);
    let url = images
        .as_array()
        .and_then(|arr| arr.iter().rev().find_map(|x| x["url"].as_str()))
        .unwrap_or_default();
    if url.starts_with("//") {
        format!("https:{url}")
    } else {
        url.to_string()
    }
}

fn browse(v: &Value) -> String {
    text(first(v, &["browseId"]))
}

fn metadata(v: &Value) -> Vec<String> {
    v.as_array()
        .into_iter()
        .flatten()
        .flat_map(|r| r["metadataParts"].as_array().into_iter().flatten())
        .map(|p| text(&p["text"]))
        .filter(|s| !s.is_empty())
        .collect()
}

fn badge(v: &Value, kind: &str) -> bool {
    match v {
        Value::Array(items) => items.iter().any(|v| badge(v, kind)),
        Value::Object(map) => map.iter().any(|(key, value)| {
            let tag = value.as_str().unwrap_or_default();
            (matches!(key.as_str(), "style" | "badgeStyle" | "iconType" | "imageName" | "overlayStyle" | "badgeType")
                && (tag == kind || tag.ends_with(&format!("_{kind}"))))
            || (kind == "SHORTS" && key == "url" && (tag.starts_with("/shorts/") || tag.contains("youtube.com/shorts/")))
            || (kind == "SHORTS" && matches!(key.as_str(), "reelWatchEndpoint" | "shortsLockupViewModel" | "shortsVideoEndpoint"))
            || (kind == "LIVE" && key == "isLive" && value == true)
            || badge(value, kind)
        }),
        _ => false,
    }
}

fn progress_number(value: &Value) -> u64 {
    value.as_f64().or_else(|| value.as_str()?.parse().ok())
        .filter(|n| n.is_finite() && *n >= 0.0).unwrap_or_default() as u64
}

fn video(v: &Value, key: &str) -> Option<Value> {
    if badge(v, "SHORTS") || badge(v, "SHORTS_LOGO_24") {
        return None;
    }
    let live = badge(v, "LIVE") || badge(v, "LIVE_NOW") || badge(v, "LIVE_BROADCAST");
    let lock = key == "lockupViewModel";
    let playlist =
        key == "playlistRenderer" || (lock && v["contentType"] == "LOCKUP_CONTENT_TYPE_PLAYLIST");
    if lock && !playlist && v["contentType"] != "LOCKUP_CONTENT_TYPE_VIDEO" {
        return None;
    }
    let id = text(
        &v[if lock {
            "contentId"
        } else if playlist {
            "playlistId"
        } else {
            "videoId"
        }],
    );
    if id.is_empty()
        || (!playlist && id.len() != 11)
        || !id
            .bytes()
            .all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-')
    {
        return None;
    }
    let title;
    let channel;
    let channel_id;
    let thumbnail;
    let avatar;
    let duration;
    let views;
    let date;
    if lock {
        let meta = &v["metadata"]["lockupMetadataViewModel"];
        let parts = metadata(first(meta, &["metadataRows"]));
        title = text(&meta["title"]);
        channel = parts.first().cloned().unwrap_or_default();
        channel_id = browse(meta);
        thumbnail = image(&v["contentImage"]);
        avatar = image(&meta["image"]);
        duration = text(&first(&v["contentImage"], &["thumbnailBadgeViewModel"])["text"]);
        views = parts.get(1).cloned().unwrap_or_default();
        date = parts.get(2).cloned().unwrap_or_default();
    } else {
        title = text(&v["title"]);
        let owner = v
            .get("shortBylineText")
            .or_else(|| v.get("longBylineText"))
            .unwrap_or(&v["ownerText"]);
        channel = text(owner);
        channel_id = browse(owner);
        thumbnail = image(v.get("thumbnail").unwrap_or(&v["thumbnails"]));
        avatar = image(first(
            v,
            &["channelThumbnailSupportedRenderers", "channelThumbnail"],
        ));
        duration = text(
            v.get("lengthText")
                .unwrap_or(&first(v, &["thumbnailOverlayTimeStatusRenderer"])["text"]),
        );
        views = text(v.get("shortViewCountText").unwrap_or(&v["viewCountText"]));
        date = text(&v["publishedTimeText"]);
    }
    if title.is_empty() {
        return None;
    }
    let mut card = json!({"live":live,"title":title,"channel":channel,"channelId":channel_id,"avatar":avatar,
        "views":views,"date":date,"thumbnail":thumbnail,"duration":duration,
        "resumeSeconds":progress_number(first(v,&["startTimeSeconds"])),
        "progress":progress_number(first(v,&["percentDurationWatched","progressBarPercentage","startPercent"])).min(100)});
    if playlist {
        card["playlistId"] = json!(id.trim_start_matches("VL"));
    } else {
        card["id"] = json!(id);
        if thumbnail.is_empty() {
            card["thumbnail"] = json!(format!("https://i.ytimg.com/vi/{id}/hqdefault.jpg"));
        }
    }
    Some(card)
}

#[derive(Default)]
struct Listing {
    seen: HashSet<String>,
    items: Vec<Value>,
    more: String,
}

impl Listing {
    fn walk(&mut self, value: &Value) {
        match value {
            Value::Array(items) => items.iter().for_each(|i| self.walk(i)),
            Value::Object(m) => {
                for (key, v) in m {
                    match key.as_str() {
                        "adSlotRenderer"
                        | "promotedVideoRenderer"
                        | "promotedSparklesWebRenderer"
                        | "reelShelfRenderer"
                        | "shortsLockupViewModel"
                        | "richShelfRenderer"
                        | "promotedSparklesTextSearchRenderer"
                        | "displayAdRenderer"
                        | "carouselAdRenderer"
                        | "reelItemRenderer"
                        | "playerAds"
                        | "adPlacements" => {}
                        "lockupViewModel"
                        | "videoRenderer"
                        | "gridVideoRenderer"
                        | "compactVideoRenderer"
                        | "playlistVideoRenderer"
                        | "playlistRenderer" => {
                            if let Some(card) = video(v, key) {
                                let id = text(card.get("id").unwrap_or(&card["playlistId"]));
                                if self.seen.insert(id) {
                                    self.items.push(card);
                                }
                            }
                        }
                        "commentThreadRenderer" => {}
                        "continuationItemRenderer" => {
                            self.more = text(&first(v, &["continuationCommand"])["token"])
                        }
                        _ => self.walk(v),
                    }
                }
            }
            _ => {}
        }
    }
}

fn comment_page(source: &Value) -> Value {
    use std::collections::HashMap;

    fn index<'a>(value: &'a Value, threads: &mut HashMap<String, &'a Value>) {
        match value {
            Value::Object(obj) => {
                if let Some(thread) = obj.get("commentThreadRenderer") {
                    threads.insert(text(first(thread, &["commentId"])), thread);
                } else if obj.contains_key("commentId") && obj.contains_key("toolbarSurfaceKey") {
                    threads.insert(text(&value["commentId"]), value);
                } else {
                    for child in obj.values() { index(child, threads); }
                }
            }
            Value::Array(items) => for item in items { index(item, threads); },
            _ => {}
        }
    }
    let mut threads = HashMap::new();
    index(source, &mut threads);
    let mutations = source["frameworkUpdates"]["entityBatchUpdate"]["mutations"]
        .as_array().map(Vec::as_slice).unwrap_or_default();
    let mut controls = HashMap::new();
    for change in mutations {
        let payload = first(&change["payload"], &["engagementToolbarSurfaceEntityPayload", "commentToolbarSurfaceEntityPayload"]);
        if payload.is_object() {
            controls.insert(text(&change["entityKey"]), payload);
            controls.insert(text(&payload["key"]), payload);
        }
    }
    controls.remove("");
    let mut entries = vec![];
    let mut comments = vec![];
    for change in mutations {
        let comment = &change["payload"]["commentEntityPayload"];
        let value = text(&comment["properties"]["content"]);
        if value.is_empty() { continue; }
        let id = text(&comment["properties"]["commentId"]);
        let thread = threads.get(&id).copied().unwrap_or(&Value::Null);
        let key = text(first(thread, &["toolbarSurfaceKey"]));
        let actions = controls.get(&key).copied().unwrap_or(thread);
        let like = first(actions, &["likeCommand","likeEndpoint"]);
        let reply = first(actions, &["replyCommand","replyEndpoint"]);
        let author = text(&comment["author"]["displayName"]);
        comments.push(format!("{}\n{}",author,value));
        entries.push(json!({
            "author":author, "avatar":text(&comment["author"]["avatarThumbnailUrl"]),
            "date":text(&comment["properties"]["publishedTime"]), "body":value,
            "likes":text(&comment["toolbar"]["likeCountNotliked"]),
            "replies":text(&comment["toolbar"]["replyCount"]),
            "replyToken":text(first(reply, &["createReplyParams"])),
            "likeToken":text(&first(like, &["performCommentActionEndpoint"])["action"]),
            "thread":text(&first(&thread["replies"], &["continuationCommand"])["token"])
        }));
    }
    let menu = &first(source, &["sortFilterSubMenuRenderer"])["subMenuItems"];
    json!({
        "comments":comments, "entries":entries,
        "createToken":text(first(source, &["createCommentParams"])),
        "popular":text(&first(&menu[0], &["continuationCommand"])["token"]),
        "newest":text(&first(&menu[1], &["continuationCommand"])["token"])
    })
}

fn description(value: &Value) -> String {
    let raw = text(value);
    let mut lines = Vec::new();
    let mut previous = "";
    for line in raw.lines() {
        let current = line.trim();
        if current != previous {
            lines.push(line);
        }
        previous = current;
    }
    lines.join("\n")
}

pub(super) fn parse(kind: &str, source: &Value) -> Result<Value, Failure> {
    if kind == "profile" {
        let avatar = image(first(source, &["accountPhoto"]));
        return Ok(json!({"avatar":avatar}));
    }
    let mut result = json!({});
    let mut list = Listing::default();
    let contents = &source["contents"];
    if kind == "comments" {
        result = comment_page(source);
    }
    if contents.is_object() {
        if kind == "video" {
            let two = &contents["twoColumnWatchNextResults"];
            list.walk(&two["secondaryResults"]);
            let details = &two["results"];
            let primary = first(details, &["videoPrimaryInfoRenderer"]);
            let secondary = first(details, &["videoSecondaryInfoRenderer"]);
            let owner = first(secondary, &["videoOwnerRenderer"]);
            result["views"] = json!(text(&first(primary, &["videoViewCountRenderer"])["viewCount"]));
            result["date"] = json!(text(&primary["dateText"]));
            result["likes"] = json!(text(&first(primary, &["likeButtonViewModel"])["likeButtonViewModel"]["toggleButtonViewModel"]["toggleButtonViewModel"]["defaultButtonViewModel"]["buttonViewModel"]["title"]));
            result["title"] = json!(text(&primary["title"]));
            result["channel"] = json!(text(&owner["title"]));
            result["channelId"] = json!(browse(&owner["navigationEndpoint"]));
            result["subscribers"] = json!(text(&owner["subscriberCountText"]));
            result["avatar"] = json!(image(&owner["thumbnail"]));
            result["description"] = json!(description(
                secondary
                    .get("attributedDescription")
                    .unwrap_or(&secondary["description"])
            ));
            let token = details["results"]["contents"]
                .as_array()
                .into_iter()
                .flatten()
                .filter_map(|item| item.get("itemSectionRenderer"))
                .find(|section| {
                    section["sectionIdentifier"] == "comment-item-section"
                        || section["targetId"] == "comments-section"
                })
                .map(|section| text(&first(section, &["continuationCommand"])["token"]))
                .unwrap_or_default();
            result["commentsToken"] = json!(token);
        } else {
            let tabs = &contents["twoColumnBrowseResultsRenderer"]["tabs"];
            if let Some(selected) = tabs.as_array().and_then(|a| {
                a.iter()
                    .map(|t| &t["tabRenderer"])
                    .find(|t| t["selected"] == true)
            }) {
                list.walk(&selected["content"]);
            } else {
                list.walk(contents);
            }
        }
        if kind == "channel" {
            let meta = &source["metadata"]["channelMetadataRenderer"];
            result["title"] = json!(text(&meta["title"]));
            result["avatar"] = json!(image(&meta["avatar"]));
            result["banner"] = json!(image(first(&source["header"], &["banner"])));
            let labels = metadata(first(&source["header"], &["metadataRows"]));
            result["subscribers"] = json!(
                labels
                    .iter()
                    .find(|s| s.contains("подпис") || s.contains("subscriber"))
                    .cloned()
                    .unwrap_or_default()
            );
        } else if kind == "playlist" {
            result["title"] = json!(text(
                &source["metadata"]["playlistMetadataRenderer"]["title"]
            ));
        }
    } else if source["onResponseReceivedActions"].is_array()
        || source["onResponseReceivedEndpoints"].is_array()
        || source["onResponseReceivedCommands"].is_array()
    {
        list.walk(&source["onResponseReceivedActions"]);
        list.walk(&source["onResponseReceivedEndpoints"]);
        list.walk(&source["onResponseReceivedCommands"]);
    } else if kind == "comments"
        && source["frameworkUpdates"]["entityBatchUpdate"]["mutations"].is_array()
    {
        list.walk(&source["continuationContents"]);
    } else {
        return Err(Failure::Format);
    }
    result["items"] = json!(list.items);
    result["continuation"] = json!(list.more);
    Ok(result)
}
#[cfg(test)]
#[path = "catalog_tests.rs"]
mod tests;
