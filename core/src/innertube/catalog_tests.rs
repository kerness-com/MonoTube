use super::*;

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
