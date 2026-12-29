if (!isServer) exitWith { -1 };
if !(serverNamespace getVariable ["DiscordEmbedBuilder_LoadSuccess", false]) exitWith { -1 };

params [["_explicitPath", "", [""]]];

private _key = call (serverNamespace getVariable ["DiscordEmbedBuilder_SessionKey", { "" }]);
private _args = if (_explicitPath isEqualTo "") then { [_key] } else { [_key, _explicitPath] };
private _res = "DiscordEmbedBuilder" callExtension ["reload", _args];
if ((_res select 1) isNotEqualTo 0) exitWith { -1 };

parseNumber (_res select 0)
