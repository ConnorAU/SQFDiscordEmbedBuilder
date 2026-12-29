class Example2 {
    webhook = "Example";
    message = "Server status update";
    username = "Arma 3 Monitor";
    avatar = "";
    tts = 0;
    threadId = "";
    threadName = "";
    suppressEmbeds = 0;
    suppressNotifications = 0;
    wait = 0;
    allowedMentionsParse[] = {};
    class Embeds {
        class Embed1: CfgDiscordEmbedTemplate {
            title = "Server Telemetry";
            description = "Generated using modern Arma 3 2.22 JSON serialization.";
            url = "https://arma3.com/";
            color = "#00FF00";
            timestamp = 1;
            class Author {
                name = "SQFDiscordEmbedBuilder";
                url = "https://github.com/ConnorAU/SQFDiscordEmbedBuilder";
                image = "";
            };
            class Footer {
                text = "Arma 3 Dedicated Server";
                image = "";
            };
            fields[] = {
                {"Product Name", "%1", 1},
                {"Short Name", "%2", 1},
                {"Version", "%3", 1},
                {"Build", "%4", 1},
                {"Branch", "%5", 1},
                {"Platform", "%7", 1},
                {"Architecture", "%8", 1}
            };
        };
    };
};
