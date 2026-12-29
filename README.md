# SQF Discord Embed Builder v2.0
![](https://github.com/ConnorAU/SQFDiscordEmbedBuilder/blob/master/SQFDiscordEmbedBuilder.png)

A Cross-platform **.NET 8 NativeAOT** Arma 3 `2.22` server extension (`DiscordEmbedBuilder_x64.dll` and `DiscordEmbedBuilder_x64.so`) and SQF addon for sending, editing, and deleting Discord webhook messages and rich embeds. using basic SQF/Arma configs so even beginners can easily send webhook messages directly from an Arma 3 Server.

## Features
- 2-step installation
- Design embeds how **you** want in Arma config format and raw SQF

## Links
* [Developer wiki](https://github.com/ConnorAU/SQFDiscordEmbedBuilder/wiki/Home)
* [Video tutorial](https://youtu.be/cEWo6Anlliw)
* [Github releases](https://github.com/ConnorAU/SQFDiscordEmbedBuilder/releases)
* [Discord](https://discord.gg/DMkxetD)


## What Changed in v2.0

- **Cross-Platform .NET 8 NativeAOT:** Compiles directly to native `DiscordEmbedBuilder_x64.dll` (Windows x64) and `DiscordEmbedBuilder_x64.so` (Linux x64) with zero `.NET Framework`, `Costura.Fody`, `UnmanagedExports`, or runtime prerequisites.
- **Zero-Dependency Parser & Native JSON:** Replaces `Maca134.Arma.Serializer`, `Newtonsoft.Json`, the `embed1..embed10` / `field1..field25` classes, and the `char(1)` empty-string hack with native Arma 3 `2.22` `toJSON` / `fromJSON` plus a clean recursive-descent SQF parser for full backward compatibility.
- **2026 Discord Webhook API Support:**
  - custom ISO-8601 timestamps, flexible color formats (`#RRGGBB`, `0xRRGGBB`, `RRGGBB`, decimal int, `[r,g,b]`).
  - Live **edit** (`PATCH`) and **delete** (`DELETE`) of webhook messages via `DiscordEmbedBuilder_fnc_editMessage` and `DiscordEmbedBuilder_fnc_deleteMessage`.
  - Automatic Discord character and embed-budget limit enforcement (`2000` content, `10` embeds, `25` fields/embed, `6000` combined embed chars).
- **Production Reliability & Security:**
  - Single pooled HTTP/2 `HttpClient` (`SocketsHttpHandler`) with per-webhook FIFO queues and automatic `429 Too Many Requests` / `X-RateLimit-Reset-After` backoff and retry.
  - Automatic chunked transfer (`chunk_begin` / `chunk_part` / `chunk_commit`) for payloads larger than Arma's `callExtension` argument limit.
  - `ExtensionCallback` async delivery receipts returning Discord `messageId` and HTTP status back to SQF.
  - Server-side `webhooks.json` alias mapping (hot-reloadable without restart) plus strict official Discord host validation (SSRF protection) and cryptographically random session keys stored in `serverNamespace`.

## Server Setup

1. Place `DiscordEmbedBuilder_x64.dll` (Windows) and/or `DiscordEmbedBuilder_x64.so` (Linux) inside your server mod folder (e.g. `@DiscordEmbedBuilder/` or `@FLX_Backend/`). On Linux dedicated servers, also create a lowercase symlink `discordembedbuilder_x64.so -> DiscordEmbedBuilder_x64.so` because Arma 3 Linux probes lowercase extension filenames.
2. Create a server-side `webhooks.json` next to the binary (see [webhooks.example.json](addon/external/webhooks.example.json)):

```json
{
  "logEnabled": true,
  "webhooks": {
    "server_logs": "https://discord.com/api/webhooks/000000000000000000/YOUR_WEBHOOK_TOKEN?wait=true"
  }
}
```

## Arma 3 2.22 SQF Usage

### Modern HashMap / JSON Send (with async callback)
```sqf
private _payload = createHashMapFromArray [
    ["username", "FLX Server"],
    ["content", "Server is online."],
    ["allowed_mentions", createHashMapFromArray [["parse", []]]],
    ["embeds", [
        createHashMapFromArray [
            ["title", "Altis RPG"],
            ["description", "Server startup complete."],
            ["color", "#2ECC71"],
            ["timestamp", true],
            ["fields", [
                createHashMapFromArray [["name", "Players"], ["value", str count allPlayers], ["inline", true]],
                createHashMapFromArray [["name", "FPS"], ["value", str round diag_fps], ["inline", true]]
            ]]
        ]
    ]]
];

["server_logs", _payload, {
    params ["_result", "_event"];
    diag_log format ["[Discord] %1 msgId=%2", _event, _result getOrDefault ["messageId", ""]];
}] call DiscordEmbedBuilder_fnc_sendJson;
```
 
## Building from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) plus MSVC Build Tools (Windows) or `clang` + `zlib1g-dev` (Linux):

```bash
# Build native Windows x64 DLL
dotnet publish extension/DiscordEmbedBuilder/DiscordEmbedBuilder.csproj -c Release -r win-x64 -o publish/win-x64

# Build native Linux x64 SO
dotnet publish extension/DiscordEmbedBuilder/DiscordEmbedBuilder.csproj -c Release -r linux-x64 -o publish/linux-x64
```
# License
https://github.com/ConnorAU/SQFDiscordEmbedBuilder/blob/master/LICENSE

