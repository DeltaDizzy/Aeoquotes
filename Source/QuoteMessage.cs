using DSharpPlus.Entities;

namespace Aeoquotes;

public struct QuoteMessage
{
    public DiscordMessageBuilder builder {get; init;}
    public List<FileStream> images {get; init;}

    public QuoteMessage(DiscordMessageBuilder builder)
    {
        this.builder = builder;
        images = [];
    }

    public QuoteMessage(DiscordMessageBuilder builder, List<FileStream> images)
    {
        this.builder = builder;
        this.images = images;
    }
}
