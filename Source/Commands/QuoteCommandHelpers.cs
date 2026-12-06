using DSharpPlus.Entities;

namespace Aeoquotes.Commands;

public partial class QuoteCommands
{

    protected enum LeaderboardType
    {
        Quoted,
        Quoter,
        Weekly_Quoted,
        Weekly_Quoter
    }

    private LeaderboardType GetLeaderboardType(string[] args)
    {
        foreach (var item in args)
        {
            Console.WriteLine(item);
        }
        // args[0] can be an int (if quoted leaderboard) or a leaderboard type
        // !q stats [quoter/quoted] [weekly] [length]
        return args switch
        {
            ["weekly"] or ["quoted", "weekly", ..] => LeaderboardType.Weekly_Quoted,
            ["quoter" or "quoters", "weekly", ..] => LeaderboardType.Weekly_Quoter,
            ["quoted", ..] => LeaderboardType.Quoted,
            ["quoter" or "quoters", ..] => LeaderboardType.Quoter,
            _  => LeaderboardType.Quoted, // if nothing matches assume it was a number/ignore it
        };
    }

    private static QuoteMessage BuildQuoteMessage(Quote quote)
    {
        string jumpUrl = $"https://discordapp.com/channels/{quote.server}/{quote.channelId}/{quote.messageId}";
        DiscordEmbedBuilder mainEmbed = new()
        {
            Title = $"#{quote.id}",
            Description = $"{quote.text}\n* <@{quote.userId}> [(Jump)]({jumpUrl})",
            Timestamp = quote.unixTime > 0 ? 
                        DateTimeOffset.FromUnixTimeSeconds(quote.unixTime) : 
                        new DateTimeOffset(DateTime.SpecifyKind(quote.dateTime, DateTimeKind.Utc)),
            Url = jumpUrl
        };

        DiscordMessageBuilder builder = new();
        List<FileStream> images = [];
        List<DiscordEmbed> embeds = [];
        if (!string.IsNullOrEmpty(quote.imageFileName))
        {
            string imagesDir = Path.Combine(Program.GetProjectRoot(), "Database", "images");
            string[] filenames = quote.imageFileName.Split(";");
            
            for (int i = 0; i < filenames.Length; i++)
            {
                // get this filepath
                string path = Path.Combine(imagesDir, filenames[i]);
                if (!File.Exists(path))
                {
                    Logger.Warn($"Missing image file for quote ${quote.id}: {path}");
                    continue;
                }

                FileStream stream = File.OpenRead(path);
                images.Add(stream);
                builder.AddFile(filenames[i], stream);

                string attachmentUrl = $"attachment://{filenames[i]}";
                if (i is 0)
                {
                    mainEmbed.WithImageUrl(attachmentUrl);
                } else
                {
                    embeds.Add(new DiscordEmbedBuilder()
                                    .WithUrl(jumpUrl)
                                    .WithImageUrl(attachmentUrl)
                                    .Build()
                    );
                }
            }
        }

        builder.AddEmbed(mainEmbed.Build());
        builder.AddEmbeds(embeds);
        return new(builder, images);
    }

    private static async Task SendQuoteMessageAsync(DiscordChannel channel, QuoteMessage quoteMessage)
    {
        try
        {
            if (quoteMessage.builder.Embeds.FirstOrDefault()?.Title is not null)
            {
                await channel.SendMessageAsync(quoteMessage.builder);
            }
            else
            {
                await channel.SendMessageAsync("Quote title was null");
            }
        }
        finally
        {
            foreach (FileStream fileStream in quoteMessage.images)
            {
                await fileStream.DisposeAsync();
            }
        }
    }

    private static ulong? TargetUserIdFromName(string name)
    {
        // check nickname, then display name, then username
        // 3 case: nobody with this nickname, one person with this nickname, multiple people with this nickname
        ulong? targetUserId = Program.Members.Count(m => (m.Nickname ?? "").ToLowerInvariant().Equals(name)) switch
            {
                <0 => throw new NameScenarioInvalidException("A negative number of users have this nickname!", NameScenario.NegativeCount, NameType.Nickname),
                1 => Program.Members.Find(m => (m.Nickname ?? "").ToLowerInvariant().Equals(name))?.Id,
                >1 or 0 => Program.Members.Count(m => m.DisplayName.ToLowerInvariant().Equals(name)) switch
                {
                    <0 => throw new NameScenarioInvalidException("A negative number of users have this display name!", NameScenario.NegativeCount, NameType.DisplayName),
                    1 => Program.Members.Find(m => m.DisplayName.ToLowerInvariant().Equals(name))?.Id,
                    >1 or 0 => Program.Members.Count(m => m.Username.ToLowerInvariant().Equals(name)) switch
                    {
                        <0 => throw new NameScenarioInvalidException("A negative number of users have this username!", NameScenario.NegativeCount, NameType.Username),
                        0 => TryGetUserIdFromQuoteList(name), // no users with this username in the server, so loook through quoes list in case they left
                        1 => Program.Members.Find(m => m.Username.ToLowerInvariant().Equals(name))?.Id,
                        >1 => throw new NameScenarioInvalidException("Multiple users have this username!", NameScenario.MultipleUsers, NameType.Username)
                    }
                }
            };
        return targetUserId;
    }

    private static ulong? TryGetUserIdFromQuoteList(string username)
    {
        // look through quotes to see if any attached nicknames match our target username
        bool quotesHaveName = Program.GetQuotes().Any(q => q.nick.ToLowerInvariant().Equals(username));
        if (quotesHaveName)
        {
            return Program.GetQuotes().Find(q => q.nick.ToLowerInvariant().Equals(username))?.userId;
        } else throw new NameScenarioInvalidException("No record of this user found in the quote db", NameScenario.ZeroCount, NameType.Nickname);
    }
}