if (!isServer) exitWith { createHashMap };
if !(serverNamespace getVariable ["DiscordEmbedBuilder_LoadSuccess", false]) exitWith { createHashMap };

private _key = call (serverNamespace getVariable ["DiscordEmbedBuilder_SessionKey", { "" }]);
private _res = "DiscordEmbedBuilder" callExtension ["status", [_key]];
if ((_res select 1) isNotEqualTo 0) exitWith { createHashMap };

private _parsed = fromJSON (_res select 0);
if (_parsed isEqualType createHashMap) exitWith { _parsed };
createHashMap
