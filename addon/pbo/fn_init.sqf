if (!isServer) exitWith {};

private _key = "DiscordEmbedBuilder" callExtension "init";
private _loaded = !(_key isEqualTo "");

serverNamespace setVariable ["DiscordEmbedBuilder_SessionKey", compileFinal str _key];
serverNamespace setVariable ["DiscordEmbedBuilder_LoadSuccess", _loaded];
serverNamespace setVariable ["DiscordEmbedBuilder_Callbacks", createHashMap];
serverNamespace setVariable ["DiscordEmbedBuilder_ReqSeq", 0];
uiNamespace setVariable ["DiscordEmbedBuilder_LoadSuccess", _loaded];

if (!_loaded) exitWith {
    diag_log "[DiscordEmbedBuilder] Failed to initialize native extension (DiscordEmbedBuilder_x64.dll / .so).";
};

private _extVersion = "DiscordEmbedBuilder" callExtension "version";
diag_log format ["[DiscordEmbedBuilder] Loaded v%1 successfully.", _extVersion];

private _existingEh = serverNamespace getVariable ["DiscordEmbedBuilder_CallbackEh", -1];
if (_existingEh >= 0) then {
    removeMissionEventHandler ["ExtensionCallback", _existingEh];
};

private _ehId = addMissionEventHandler ["ExtensionCallback", {
    params ["_name", "_function", "_data"];
    if (_name isNotEqualTo "DiscordEmbedBuilder") exitWith {};

    private _parsed = fromJSON _data;
    if !(_parsed isEqualType createHashMap) exitWith {
        diag_log format ["[DiscordEmbedBuilder] Callback (%1): %2", _function, _data];
    };

    private _ok = _parsed getOrDefault ["ok", false];
    if (!_ok) then {
        diag_log format ["[DiscordEmbedBuilder] Delivery error (%1): %2", _parsed getOrDefault ["status", 0], _parsed getOrDefault ["error", "unknown"]];
    };

    private _reqId = _parsed getOrDefault ["requestId", ""];
    if (_reqId isEqualTo "") exitWith {};

    private _callbacks = serverNamespace getVariable ["DiscordEmbedBuilder_Callbacks", createHashMap];
    private _cb = _callbacks deleteAt _reqId;
    if (!isNil "_cb" && { _cb isEqualType {} }) then {
        [_parsed, _function] call _cb;
    };
}];

serverNamespace setVariable ["DiscordEmbedBuilder_CallbackEh", _ehId];
