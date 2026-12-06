using System.Text;
using DSharpPlus;
using DSharpPlus.Entities;
using log4net;
using log4net.Config;
using Aeoquotes.Commands;
using DSharpPlus.Commands;
using DSharpPlus.Commands.Processors.TextCommands;
using DSharpPlus.Commands.Processors.TextCommands.Parsing;
using Microsoft.EntityFrameworkCore;
using System.Linq;

namespace Aeoquotes;

internal class Program
{
    static List<Quote> quotes = [];
    public static long maxQuoteId = 0;
    public static QuotesContext? Database {get; private set;}
    public static string emojiName = ":thought_balloon:";
    public static List<DiscordMember> Members {get; private set;} = [];
    public static List<Quote> GetQuotes() => quotes;
    private static HttpClient httpClient = new();
    public static readonly ILog Logger = LogManager.GetLogger(typeof(Program));

    private static async Task Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        XmlConfigurator.Configure(new FileInfo($"{GetProjectRoot()}/log4netconfig.xml"));
        // ensure image storage is there
        string imagesDir = Path.Combine(GetProjectRoot(), "Database", "images");
        Directory.CreateDirectory(imagesDir);      
        
        using QuotesContext db = new();
        db.Database.Migrate();
        Database = db;
        Logger.Info($"Database connected: {db.Quotes.Any()}");
        quotes = [.. db.Quotes];
        maxQuoteId = quotes.Max(q => q.id);
        Logger.Info($"Loaded {db.Quotes.Count()} quotes successfully");

        string token = Environment.GetEnvironmentVariable("DISCORD_TOKEN")
            ?? (File.Exists($"{GetProjectRoot()}/token.txt")
                ? File.ReadAllText($"{GetProjectRoot()}/token.txt").Trim()
                : throw new InvalidOperationException("No token found in DISCORD_TOKEN or token.txt"));

        DiscordClientBuilder builder = DiscordClientBuilder.CreateDefault(token, DiscordIntents.AllUnprivileged | DiscordIntents.MessageContents | DiscordIntents.GuildMembers);
        builder.ConfigureEventHandlers((handler) =>
        {
            handler.HandleMessageReactionAdded(async (client, args) =>
            {
                if (args.Message.Reactions.Any(react => react.Emoji.GetDiscordName().Equals(emojiName)))
                {
                    if (!quotes.Any(q => q.messageId == args.Message.Id)) // if the subset of the quotes list where the message id matches this message is empty, we havent quoted it yet
                    {
                        // get the quoter
                        DiscordUser quoter = args.User;
                        // get the message ourselves because a lot of the fields are null
                        DiscordChannel channel = await client.GetChannelAsync(args.Channel.Id);
                        DiscordMessage message = await channel.GetMessageAsync(args.Message.Id);
                        if (message.Author is not null && !message.Author.IsBot)
                        {
                            // get author
                            DiscordMember author = await channel.Guild.GetMemberAsync(message.Author.Id);

                            // get attachments
                            var attachments = message.Attachments.Where(file => AttachmentIsImage(file) && file.FileSize <= 8e6).Take(4).ToList();

                            if (string.IsNullOrWhiteSpace(message.Content) && attachments.Count() is 0)
                            {
                                await channel.SendMessageAsync("Nothing to Quote");
                                return;
                            }

                            // download images
                            long quoteId = quotes.Last().id + 1;
                            List<string> fileNames = [];
                            for (int i = 0; i < attachments.Count(); i++)
                            {
                                try
                                {
                                    string? ext = Path.GetExtension(attachments[i].FileName);
                                    if (string.IsNullOrEmpty(ext))
                                    {
                                        await channel.SendMessageAsync($"Attachment {i} has no extension!");
                                        continue;
                                    }
                                    string fileName = $"quote_{quoteId}_{i}{ext}";
                                    string filePath = Path.Combine(imagesDir, fileName);
                                    using HttpResponseMessage response = await httpClient.GetAsync(attachments[i].Url);
                                    response.EnsureSuccessStatusCode();
                                    await using FileStream fs = File.Create(filePath);
                                    await response.Content.CopyToAsync(fs);

                                    fileNames.Add(fileName);
                                }
                                catch (Exception ex)
                                {
                                    string errorString = $"Failed to download attachment {attachments[i].FileName}: {ex.Message}";
                                    Logger.Error(errorString);
                                    await channel.SendMessageAsync(errorString);
                                }
                                
                            }

                            string? savedAttachments = fileNames.Any() ? string.Join(";", fileNames) : null;

                            Quote newQuote = new(
                                quoteId,
                                author.DisplayName,
                                userId: author.Id,
                                channel.Name,
                                channel.Id,
                                channel.Guild.Id,
                                message.Content ?? "",
                                message.Id,
                                message.CreationTimestamp.ToUnixTimeSeconds(),
                                new DateTime(1970, 1, 1, 0, 0, 0).AddSeconds(message.CreationTimestamp.ToUnixTimeSeconds()).ToUniversalTime(),
                                quoter.Username,
                                quoter.Id,
                                savedAttachments
                            );

                            quotes.Add(newQuote);
                            db.Add(newQuote);
                            int newQuotes = db.SaveChanges();
                            Logger.Info($"{newQuotes} quotes saved");
                            if (newQuotes is 1)
                            {
                                maxQuoteId++;
                                await message.CreateReactionAsync(
                                    message.Reactions.First(
                                        react => react.Emoji.GetDiscordName().Equals(emojiName)
                                    ).Emoji
                                );
                                await channel.SendMessageAsync($"Quote added as #{quotes.Last().id} by {quoter.Username} ({message.JumpLink})");
                            }
                            else
                            {
                                await channel.SendMessageAsync("Quote failed to add");
                            }
                        }
                        else
                        {
                            Logger.Warn("Author is null!");
                        }
                    }
                }
            });

            handler.HandleGuildMemberAdded(async (client, args) =>
            {
                Members.Add(args.Member);
            });
        });

        builder.UseCommands((IServiceProvider serviceProvider, CommandsExtension extension) =>
        {
            extension.AddCommands([typeof(QuoteCommands)/*, typeof(HelpCommands)*/]);
            TextCommandProcessor textCommandProcessor = new(new()
            {
               PrefixResolver = new DefaultPrefixResolver(true, "!").ResolvePrefixAsync 
            });
            extension.AddProcessor(textCommandProcessor);
        }, new CommandsConfiguration()
        {
            RegisterDefaultCommandProcessors = true
        });

        DiscordClient discord = builder.Build();
        DiscordActivity status = new("the quotathon", DiscordActivityType.Watching);
        
        await discord.ConnectAsync(status, DiscordUserStatus.Online);
        Logger.Info("Connected!");
        var aots = await discord.GetGuildAsync(933937980224196608);
        
        var members = aots.GetAllMembersAsync();
        await foreach (var user in members)
        {
            Members.Add(user);
        }
        await Task.Delay(-1);
    }

    public static string GetProjectRoot()
    {
        string projectRoot = System.IO.Directory.GetCurrentDirectory();

        Logger.Info($"Assuming root folder is {projectRoot}");

        return projectRoot;
    }

    public static void RemoveQuote(long quoteId, DiscordChannel? channel = null)
    {
        Quote? toRemove = quotes.Find(q => q.id == quoteId);
        if (toRemove is not null)
        {
            if (toRemove.imageFileName is not null)
            {
                string imageDir = Path.Combine(GetProjectRoot(), "Database", "images");
                var imagesToRemove = toRemove.imageFileName.Split(';');
                foreach (var path in imagesToRemove)
                {
                    try
                    {
                        File.Delete(Path.Combine(imageDir, path));
                    }
                    catch (Exception ex)
                    {
                        string error = $"Failed to delete image {path}: {ex.Message}";
                        Logger.Error(error);
                        channel?.SendMessageAsync(error);
                    }
                }
            }
            quotes.Remove(toRemove);
            var removed = Database?.Remove(toRemove);
            Database?.SaveChanges();
        }
    }

    private static bool AttachmentIsImage(DiscordAttachment attachment)
    {
        if (attachment.MediaType is not null)
        {
            // cant embed svgs
            return attachment.MediaType.StartsWith("image/") && !attachment.MediaType.Contains("svg");
        }

        // if mediatype is null but its still an image via file extension, still accept it
        string ext = Path.GetExtension(attachment.FileName ?? "").ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp";
    }
}