if (!isServer) exitWith { false };
if !(serverNamespace getVariable ["DiscordEmbedBuilder_LoadSuccess", false]) exitWith { false };

params [
    ["_webhookName", "", [""]],
    ["_message", "", [""]],
    ["_username", "", [""]],
    ["_avatar", "", [""]],
    ["_tts", false, [true]],
    ["_embeds", [], [[]]],
    ["_options", createHashMap, [createHashMap]],
    ["_callback", {}, [{}]]
];

[_webhookName, _message, _username, _avatar, _tts, _embeds, _options, _callback] call DiscordEmbedBuilder_fnc_send
