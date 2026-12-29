if (!isServer) exitWith { false };
if !(serverNamespace getVariable ["DiscordEmbedBuilder_LoadSuccess", false]) exitWith { false };

params [
    ["_template", "", [""]],
    ["_textParameters", [], [[]]],
    ["_callback", {}, [{}]]
];

private _cfgDir = configFile >> "CfgDiscordEmbedBuilder" >> _template;
if (isNull _cfgDir) exitWith { false };

private _formatText = {
    params [["_str", "", [""]]];
    if (_str isEqualTo "" || { count _textParameters isEqualTo 0 }) exitWith { _str };
    format ([_str] + _textParameters)
};

private _webhookName = getText (_cfgDir >> "webhook");
private _message = [getText (_cfgDir >> "message")] call _formatText;
private _username = [getText (_cfgDir >> "username")] call _formatText;
private _avatar = getText (_cfgDir >> "avatar");
private _tts = (getNumber (_cfgDir >> "tts")) isEqualTo 1;

private _options = createHashMap;
private _threadId = [getText (_cfgDir >> "threadId")] call _formatText;
if (_threadId isNotEqualTo "") then { _options set ["thread_id", _threadId]; };

private _threadName = [getText (_cfgDir >> "threadName")] call _formatText;
if (_threadName isNotEqualTo "") then { _options set ["thread_name", _threadName]; };

private _appliedTags = getArray (_cfgDir >> "appliedTags");
if (count _appliedTags > 0) then { _options set ["applied_tags", _appliedTags]; };

if ((getNumber (_cfgDir >> "suppressEmbeds")) isEqualTo 1) then { _options set ["suppressEmbeds", true]; };
if ((getNumber (_cfgDir >> "suppressNotifications")) isEqualTo 1) then { _options set ["suppressNotifications", true]; };
if ((getNumber (_cfgDir >> "wait")) isEqualTo 1) then { _options set ["wait", true]; };

if (isArray (_cfgDir >> "allowedMentionsParse")) then {
    _options set ["allowed_mentions", createHashMapFromArray [["parse", getArray (_cfgDir >> "allowedMentionsParse")]]];
};

private _embedsCfg = _cfgDir >> "Embeds";
private _embedClasses = if (isClass _embedsCfg) then {
    configProperties [_embedsCfg, "isClass _x", true]
} else {
    []
};

private _embeds = [];
{
    private _embedCfg = _embedsCfg >> configName _x;
    private _embedMap = createHashMap;

    private _title = [getText (_embedCfg >> "title")] call _formatText;
    private _description = [getText (_embedCfg >> "description")] call _formatText;
    private _url = getText (_embedCfg >> "url");
    private _color = [getText (_embedCfg >> "color")] call _formatText;
    private _thumbnail = getText (_embedCfg >> "thumbnail");
    private _image = getText (_embedCfg >> "image");

    if (_title isNotEqualTo "") then { _embedMap set ["title", _title]; };
    if (_description isNotEqualTo "") then { _embedMap set ["description", _description]; };
    if (_url isNotEqualTo "") then { _embedMap set ["url", _url]; };
    if (_color isNotEqualTo "") then { _embedMap set ["color", _color]; };
    if (_thumbnail isNotEqualTo "") then { _embedMap set ["thumbnail", _thumbnail]; };
    if (_image isNotEqualTo "") then { _embedMap set ["image", _image]; };

    if (isText (_embedCfg >> "timestamp")) then {
        private _tsText = [getText (_embedCfg >> "timestamp")] call _formatText;
        if (_tsText isNotEqualTo "") then { _embedMap set ["timestamp", _tsText]; };
    } else {
        if ((getNumber (_embedCfg >> "timestamp")) isEqualTo 1) then { _embedMap set ["timestamp", true]; };
    };

    private _authorName = [getText (_embedCfg >> "Author" >> "name")] call _formatText;
    if (_authorName isNotEqualTo "") then {
        private _authorMap = createHashMapFromArray [["name", _authorName]];
        private _authorUrl = getText (_embedCfg >> "Author" >> "url");
        private _authorImg = getText (_embedCfg >> "Author" >> "image");
        if (_authorUrl isNotEqualTo "") then { _authorMap set ["url", _authorUrl]; };
        if (_authorImg isNotEqualTo "") then { _authorMap set ["icon_url", _authorImg]; };
        _embedMap set ["author", _authorMap];
    };

    private _footerText = [getText (_embedCfg >> "Footer" >> "text")] call _formatText;
    if (_footerText isNotEqualTo "") then {
        private _footerMap = createHashMapFromArray [["text", _footerText]];
        private _footerImg = getText (_embedCfg >> "Footer" >> "image");
        if (_footerImg isNotEqualTo "") then { _footerMap set ["icon_url", _footerImg]; };
        _embedMap set ["footer", _footerMap];
    };

    private _fields = [];
    {
        _x params [
            ["_fieldName", "", [""]],
            ["_fieldContent", "", [""]],
            ["_fieldInline", 0, [0, true]]
        ];
        private _fn = [_fieldName] call _formatText;
        private _fc = [_fieldContent] call _formatText;
        private _inline = if (_fieldInline isEqualType 0) then { _fieldInline isEqualTo 1 } else { _fieldInline };
        if (_fn isNotEqualTo "" && { _fc isNotEqualTo "" }) then {
            _fields pushBack (createHashMapFromArray [["name", _fn], ["value", _fc], ["inline", _inline]]);
        };
    } forEach getArray (_embedCfg >> "fields");

    if (count _fields > 0) then { _embedMap set ["fields", _fields]; };
    if (count _embedMap > 0) then { _embeds pushBack _embedMap; };
} forEach _embedClasses;

[_webhookName, _message, _username, _avatar, _tts, _embeds, _options, _callback] call DiscordEmbedBuilder_fnc_send
