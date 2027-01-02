use super::*;

#[test]
fn history_progress_from_modern_and_legacy_cards() {
    let data = json!({"contents":{"items":[
        {"lockupViewModel":{"contentId":"abcdefghijk","contentType":"LOCKUP_CONTENT_TYPE_VIDEO",
            "metadata":{"lockupMetadataViewModel":{"title":{"content":"Test"}}},
            "progressBar":{"startPercent":90},"watchEndpoint":{"startTimeSeconds":180}}},
        {"videoRenderer":{"title":"Old","videoId":"oldvideo001","percentDurationWatched":"52"}}
    ]}});
    let result = parse("history", &data).unwrap();
    assert_eq!(result["items"][0]["progress"], 90);
    assert_eq!(result["items"][0]["resumeSeconds"], 180);
    assert_eq!(result["items"][1]["progress"], 52);
}

#[test]
fn description_drops_adjacent_duplicate_lines_only() {
    let data = json!({"content":"Intro\nIntro \n\n\nSecond\nIntro"});
    assert_eq!(description(&data), "Intro\n\nSecond\nIntro");
}

#[test]
fn extracts_metadata_without_ads_and_shorts() {
    let lock = json!({"lockupViewModel":{
        "contentId":"abcdefghijk","contentType":"LOCKUP_CONTENT_TYPE_VIDEO",
        "metadata":{"lockupMetadataViewModel":{"title":{"content":"Название"}}}
    }});
    let data = json!({"contents":{"items":[
        {"adSlotRenderer":{"videoRenderer":{"title":"Реклама","videoId":"promoted001"}}},
        {"videoRenderer":{"title":"Short","videoId":"shorts00001","thumbnailOverlays":[{"thumbnailOverlayTimeStatusRenderer":{"style":"SHORTS"}}]}},
        lock,lock,{"continuationItemRenderer":{"continuationEndpoint":{"continuationCommand":{"token":"next-page"}}}}
    ]}});
    let result = parse("home", &data).unwrap();
    assert_eq!(result["items"].as_array().unwrap().len(), 1);
    assert_eq!(result["items"][0]["title"], "Название");
    assert_eq!(result["continuation"], "next-page");
}

#[test]
fn comments_use_only_the_comment_section() {
    let data = json!({"contents":{"twoColumnWatchNextResults":{"results":{"results":{"contents":[
        {"continuationCommand":{"token":"unrelated"}},
        {"itemSectionRenderer":{"targetId":"comments-section","continuationCommand":{"token":"thread"}}}
    ]}}}}});
    let parsed = parse("video", &data).unwrap();
    assert_eq!(parsed["commentsToken"], "thread");
}

#[test]
fn rejects_empty_or_changed_response() {
    assert_eq!(parse("home", &json!({})), Err(Failure::Format));
}

#[test]
fn separates_streams_and_suppresses_modern_shorts() {
    let feed = json!({"contents":{"items":[
        {"lockupViewModel":{"contentType":"LOCKUP_CONTENT_TYPE_VIDEO","contentId":"abcdefghijk",
         "metadata":{"lockupMetadataViewModel":{"title":{"content":"Short"}}},
         "rendererContext":{"command":{"url":"/shorts/abcdefghijk"}}}},
        {"videoRenderer":{"videoId":"12345678901","title":"Live","badges":[{"metadataBadgeRenderer":{"style":"BADGE_STYLE_TYPE_LIVE_NOW"}}]}},
        {"videoRenderer":{"videoId":"abcdefghij2","title":"Live archive"}}
    ]}});
    let result = parse("subscriptions", &feed).unwrap();
    assert_eq!(result["items"].as_array().unwrap().len(), 2);
    assert_eq!(result["items"][0]["live"], true);
    assert_eq!(result["items"][1]["live"], false);
}

#[test]
fn maps_actions_to_the_right_comment_and_keeps_page_cursor() {
    let data = json!({
        "onResponseReceivedEndpoints":[{"appendContinuationItemsAction":{"continuationItems":[
            {"commentThreadRenderer":{
                "commentViewModel":{"commentId":"second","toolbarSurfaceKey":"toolbar"},
                "replies":{"continuationCommand":{"token":"thread"}}
            }},
            {"continuationItemRenderer":{"continuationCommand":{"token":"page"}}}
        ]}}],
        "frameworkUpdates":{"entityBatchUpdate":{"mutations":[
            {"payload":{"commentEntityPayload":{"properties":{"commentId":"first","content":"First"}}}},
            {"payload":{"commentEntityPayload":{"properties":{"commentId":"second","content":"Second"}}}},
            {"entityKey":"toolbar","payload":{"engagementToolbarSurfaceEntityPayload":{
                "likeCommand":{"performCommentActionEndpoint":{"action":"vote"}},
                "replyCommand":{"createReplyParams":"respond"}
            }}}
        ]}}
    });
    let page = parse("comments", &data).unwrap();
    assert_eq!(page["entries"][0]["likeToken"], "");
    assert_eq!(page["entries"][1]["likeToken"], "vote");
    assert_eq!(page["entries"][1]["replyToken"], "respond");
    assert_eq!(page["entries"][1]["thread"], "thread");
    assert_eq!(page["continuation"], "page");
}
