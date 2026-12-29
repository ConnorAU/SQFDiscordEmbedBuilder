if (!isServer) exitWith { false };
if !(serverNamespace getVariable ["DiscordEmbedBuilder_LoadSuccess", false]) exitWith { false };

params [
    ["_webhook", "", [""]],
    ["_message", "", [""]],
    ["_username", "", [""]],
    ["_avatar", "", [""]],
    ["_tts", false, [true]],
    ["_embeds", [], [[]]],
    ["_options", createHashMap, [createHashMap]],
    ["_callback", {}, [{}]]
];

private _payload = createHashMap;

if (_message isNotEqualTo "") then { _payload set ["content", _message]; };
if (_username isNotEqualTo "") then { _payload set ["username", _username]; };
if (_avatar isNotEqualTo "") then { _payload set ["avatar_url", _avatar]; };
if (_tts) then { _payload set ["tts", true]; };

private _cleanEmbeds = [];
{
    if (_x isEqualType createHashMap) then {
        _cleanEmbeds pushBack _x;
    } else {
        if (_x isEqualType []) then {
            _x params [
                ["_title", "", [""]],
                ["_description", "", [""]],
                ["_url", "", [""]],
                ["_color", "", ["", 0, []]],
                ["_timestamp", false, [true, 0, ""]],
                ["_thumbnail", "", [""]],
                ["_image", "", [""]],
                ["_author", [], [[], createHashMap]],
                ["_footer", [], [[], createHashMap]],
                ["_fields", [], [[]]]
            ];

            private _embedMap = createHashMap;
            if (_title isNotEqualTo "") then { _embedMap set ["title", _title]; };
            if (_description isNotEqualTo "") then { _embedMap set ["description", _description]; };
            if (_url isNotEqualTo "") then { _embedMap set ["url", _url]; };
            if (!(_color isEqualTo "")) then { _embedMap set ["color", _color]; };
            if (!(_timestamp isEqualTo false) && { !(_timestamp isEqualTo 0) } && { !(_timestamp isEqualTo "") }) then {
                _embedMap set ["timestamp", _timestamp];
            };
            if (_thumbnail isNotEqualTo "") then { _embedMap set ["thumbnail", _thumbnail]; };
            if (_image isNotEqualTo "") then { _embedMap set ["image", _image]; };

            if (_author isEqualType createHashMap) then {
                if (count _author > 0) then { _embedMap set ["author", _author]; };
            } else {
                if (count _author > 0) then {
                    _author params [["_aName", "", [""]], ["_aUrl", "", [""]], ["_aIcon", "", [""]]];
                    if (_aName isNotEqualTo "") then {
                        private _am = createHashMapFromArray [["name", _aName]];
                        if (_aUrl isNotEqualTo "") then { _am set ["url", _aUrl]; };
                        if (_aIcon isNotEqualTo "") then { _am set ["icon_url", _aIcon]; };
                        _embedMap set ["author", _am];
                    };
                };
            };

            if (_footer isEqualType createHashMap) then {
                if (count _footer > 0) then { _embedMap set ["footer", _footer]; };
            } else {
                if (count _footer > 0) then {
                    _footer params [["_fText", "", [""]], ["_fIcon", "", [""]]];
                    if (_fText isNotEqualTo "") then {
                        private _fm = createHashMapFromArray [["text", _fText]];
                        if (_fIcon isNotEqualTo "") then { _fm set ["icon_url", _fIcon]; };
                        _embedMap set ["footer", _fm];
                    };
                };
            };

            private _fieldMaps = [];
            {
                if (_x isEqualType createHashMap) then {
                    _fieldMaps pushBack _x;
                } else {
                    if (_x isEqualType []) then {
                        _x params [["_fn", "", [""]], ["_fv", "", [""]], ["_fi", false, [true, 0]]];
                        if (_fn isNotEqualTo "" && { _fv isNotEqualTo "" }) then {
                            private _isInline = if (_fi isEqualType 0) then { _fi isEqualTo 1 } else { _fi };
                            _fieldMaps pushBack (createHashMapFromArray [["name", _fn], ["value", _fv], ["inline", _isInline]]);
                        };
                    };
                };
            } forEach _fields;

            if (count _fieldMaps > 0) then { _embedMap set ["fields", _fieldMaps]; };
            if (count _embedMap > 0) then { _cleanEmbeds pushBack _embedMap; };
        };
    };
} forEach _embeds;

if (count _cleanEmbeds > 0) then { _payload set ["embeds", _cleanEmbeds]; };

{
    _payload set [_x, _y];
} forEach _options;

[_webhook, _payload, _callback] call DiscordEmbedBuilder_fnc_sendJson
