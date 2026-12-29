#include "\@DiscordEmbedBuilder\external\_config.cpp"

class CfgPatches {
    class CAU_DiscordEmbedBuilder {
        name = "DiscordEmbedBuilder";
        author = "ConnorAU, Ni1kko";
        url = "https://github.com/ConnorAU/SQFDiscordEmbedBuilder";
        requiredVersion = 2.22;
        requiredAddons[] = {};
        units[] = {};
        weapons[] = {};
    };
};

class CfgFunctions {
    class CAU_DiscordEmbedBuilder {
        tag = "DiscordEmbedBuilder";
        class Scripts {
            file = "\cau\discordembedbuilder";
            class init { preInit = 1; };
            class buildCfg {};
            class buildSqf {};
            class send {};
            class sendJson {};
            class editMessage {};
            class deleteMessage {};
            class status {};
            class reloadWebhooks {};
        };
    };
};
