if (!isServer) exitWith { false };
if !(serverNamespace getVariable ["DiscordEmbedBuilder_LoadSuccess", false]) exitWith { false };

params [
    ["_webhook", "", [""]],
    ["_messageId", "", [""]],
    ["_threadId", "", [""]],
    ["_callback", {}, [{}]]
];

if (_webhook isEqualTo "" || { _messageId isEqualTo "" }) exitWith { false };

private _cfgWebhook = getText (configFile >> "CfgDiscordEmbedWebhooks" >> _webhook);
private _resolvedWebhook = if (_cfgWebhook isNotEqualTo "") then { _cfgWebhook } else { _webhook };
private _key = call (serverNamespace getVariable ["DiscordEmbedBuilder_SessionKey", { "" }]);
if (_key isEqualTo "") exitWith { false };

private _requestId = "";
if (!(_callback isEqualTo {})) then {
    private _seq = (serverNamespace getVariable ["DiscordEmbedBuilder_ReqSeq", 0]) + 1;
    serverNamespace setVariable ["DiscordEmbedBuilder_ReqSeq", _seq];
    _requestId = format ["deb_%1_%2", _seq, round (diag_tickTime * 1000)];
    private _callbacks = serverNamespace getVariable ["DiscordEmbedBuilder_Callbacks", createHashMap];
    _callbacks set [_requestId, _callback];
};

private _res = "DiscordEmbedBuilder" callExtension ["delete", [_key, _resolvedWebhook, _messageId, _threadId, _requestId]];
(_res select 1) isEqualTo 0
