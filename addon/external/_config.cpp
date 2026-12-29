class CfgDiscordEmbedWebhooks {
    Example = "000000000000000000/XXXXXXX_XXXXXXXXXXXXXXX_XXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXXX";
};

class CfgDiscordEmbedTemplate {
    title = "";
    description = "";
    url = "";
    color = "";
    timestamp = 0;
    thumbnail = "";
    image = "";
    class Author {
        name = "";
        url = "";
        image = "";
    };
    class Footer {
        text = "";
        image = "";
    };
    fields[] = {};
};

class CfgDiscordEmbedBuilder {
    #include "\@DiscordEmbedBuilder\external\Example.cpp"
    #include "\@DiscordEmbedBuilder\external\Example2.cpp"
};
