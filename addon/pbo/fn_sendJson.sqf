if (!isServer) exitWith { false };
if !(serverNamespace getVariable ["DiscordEmbedBuilder_LoadSuccess", false]) exitWith { false };

params [
    ["_webhook", "", [""]],
    ["_payload", createHashMap, [createHashMap, ""]],
    ["_callback", {}, [{}]],
    ["_action", "send", [""]],
    ["_messageId", "", [""]],
    ["_threadId", "", [""]]
];

if (_webhook isEqualTo "") exitWith { false };

private _cfgWebhook = getText (configFile >> "CfgDiscordEmbedWebhooks" >> _webhook);
private _resolvedWebhook = if (_cfgWebhook isNotEqualTo "") then { _cfgWebhook } else { _webhook };

private _requestId = "";
if (!(_callback isEqualTo {})) then {
    private _seq = (serverNamespace getVariable ["DiscordEmbedBuilder_ReqSeq", 0]) + 1;
    serverNamespace setVariable ["DiscordEmbedBuilder_ReqSeq", _seq];
    _requestId = format ["deb_%1_%2", _seq, round (diag_tickTime * 1000)];
    private _callbacks = serverNamespace getVariable ["DiscordEmbedBuilder_Callbacks", createHashMap];
    _callbacks set [_requestId, _callback];

    if (_payload isEqualType createHashMap && { _action isEqualTo "send" }) then {
        _payload set ["wait", true];
    };
};

private _json = if (_payload isEqualType "") then { _payload } else { toJSON _payload };
if (_json isEqualTo "") exitWith { false };

private _key = call (serverNamespace getVariable ["DiscordEmbedBuilder_SessionKey", { "" }]);
if (_key isEqualTo "") exitWith { false };

private _maxDirectLen = 7500;
private _chunkSize = 7000;

if (count _json > _maxDirectLen) exitWith {
    private _seq = (serverNamespace getVariable ["DiscordEmbedBuilder_ReqSeq", 0]) + 1;
    serverNamespace setVariable ["DiscordEmbedBuilder_ReqSeq", _seq];
    private _transferId = format ["tx_%1_%2", _seq, round (diag_tickTime * 1000)];

    private _beginRes = "DiscordEmbedBuilder" callExtension ["chunk_begin", [_key, _transferId, _resolvedWebhook, _action, _messageId, _threadId]];
    if ((_beginRes select 1) isNotEqualTo 0) exitWith {
        diag_log format ["[DiscordEmbedBuilder] chunk_begin failed: %1", _beginRes select 0];
        false
    };

    private _totalLen = count _json;
    private _offset = 0;
    private _failed = false;
    while { _offset < _totalLen } do {
        private _part = _json select [_offset, _chunkSize];
        private _partRes = "DiscordEmbedBuilder" callExtension ["chunk_part", [_key, _transferId, _part]];
        if ((_partRes select 1) isNotEqualTo 0) exitWith {
            diag_log format ["[DiscordEmbedBuilder] chunk_part failed: %1", _partRes select 0];
            _failed = true;
        };
        _offset = _offset + _chunkSize;
    };
    if (_failed) exitWith { false };

    private _commitArgs = if (_requestId isEqualTo "") then { [_key, _transferId] } else { [_key, _transferId, _requestId] };
    private _commitRes = "DiscordEmbedBuilder" callExtension ["chunk_commit", _commitArgs];
    (_commitRes select 1) isEqualTo 0
};

private _res = if (_action isEqualTo "edit") then {
    "DiscordEmbedBuilder" callExtension ["edit", [_key, _resolvedWebhook, _messageId, _json, _threadId, _requestId]]
} else {
    if (_requestId isEqualTo "") then {
        "DiscordEmbedBuilder" callExtension ["send", [_key, _resolvedWebhook, _json]]
    } else {
        "DiscordEmbedBuilder" callExtension ["send", [_key, _resolvedWebhook, _json, _requestId]]
    }
};

if ((_res select 1) isNotEqualTo 0) exitWith {
    diag_log format ["[DiscordEmbedBuilder] %1 failed (%2): %3", _action, _res select 1, _res select 0];
    false
};

true
