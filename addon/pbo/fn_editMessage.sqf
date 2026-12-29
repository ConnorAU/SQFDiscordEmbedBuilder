if (!isServer) exitWith { false };
if !(serverNamespace getVariable ["DiscordEmbedBuilder_LoadSuccess", false]) exitWith { false };

params [
    ["_webhook", "", [""]],
    ["_messageId", "", [""]],
    ["_payload", createHashMap, [createHashMap, ""]],
    ["_threadId", "", [""]],
    ["_callback", {}, [{}]]
];

if (_webhook isEqualTo "" || { _messageId isEqualTo "" }) exitWith { false };

[_webhook, _payload, _callback, "edit", _messageId, _threadId] call DiscordEmbedBuilder_fnc_sendJson
