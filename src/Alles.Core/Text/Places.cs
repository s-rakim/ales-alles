namespace Alles.Core.Text;

/// <summary>Websites and programs that "press [name]" or "open [name]" can launch.</summary>
public static class Places
{
    static readonly Dictionary<string, string> Sites = new()
    {
        ["google"] = "google.com", ["gmail"] = "mail.google.com", ["g mail"] = "mail.google.com", ["google docs"] = "docs.google.com",
        ["google drive"] = "drive.google.com", ["google maps"] = "maps.google.com", ["google calendar"] = "calendar.google.com",
        ["google sheets"] = "sheets.google.com", ["google translate"] = "translate.google.com", ["youtube"] = "youtube.com",
        ["you tube"] = "youtube.com", ["amazon"] = "amazon.com", ["wikipedia"] = "wikipedia.org", ["facebook"] = "facebook.com",
        ["instagram"] = "instagram.com", ["twitter"] = "x.com", ["linkedin"] = "linkedin.com", ["linked in"] = "linkedin.com",
        ["reddit"] = "reddit.com", ["whatsapp"] = "web.whatsapp.com", ["netflix"] = "netflix.com", ["spotify"] = "open.spotify.com",
        ["github"] = "github.com", ["git hub"] = "github.com", ["stack overflow"] = "stackoverflow.com", ["notion"] = "notion.so",
        ["slack"] = "app.slack.com", ["discord"] = "discord.com/app", ["trello"] = "trello.com", ["asana"] = "app.asana.com",
        ["figma"] = "figma.com", ["canva"] = "canva.com", ["dropbox"] = "dropbox.com", ["zoom"] = "zoom.us", ["teams"] = "teams.microsoft.com",
        ["one drive"] = "onedrive.live.com", ["onedrive"] = "onedrive.live.com", ["office"] = "office.com", ["bing"] = "bing.com",
        ["yahoo"] = "yahoo.com", ["duckduckgo"] = "duckduckgo.com", ["ebay"] = "ebay.com", ["etsy"] = "etsy.com", ["walmart"] = "walmart.com",
        ["paypal"] = "paypal.com", ["chat gpt"] = "chatgpt.com", ["chatgpt"] = "chatgpt.com", ["gemini"] = "gemini.google.com",
        ["salesforce"] = "login.salesforce.com", ["hubspot"] = "app.hubspot.com", ["wordpress"] = "wordpress.com", ["substack"] = "substack.com",
        ["medium"] = "medium.com", ["pinterest"] = "pinterest.com", ["tiktok"] = "tiktok.com", ["twitch"] = "twitch.tv", ["hacker news"] = "news.ycombinator.com",
        ["bbc"] = "bbc.com", ["cnn"] = "cnn.com", ["uptodate"] = "uptodate.com", ["up to date"] = "uptodate.com", ["pubmed"] = "pubmed.ncbi.nlm.nih.gov",
    };

    static readonly Dictionary<string, string> Programs = new()
    {
        ["word"] = "winword", ["excel"] = "excel", ["outlook"] = "outlook", ["powerpoint"] = "powerpnt", ["power point"] = "powerpnt",
        ["onenote"] = "onenote", ["one note"] = "onenote", ["notepad"] = "notepad", ["calculator"] = "calc", ["paint"] = "mspaint",
        ["file explorer"] = "explorer", ["explorer"] = "explorer", ["task manager"] = "taskmgr", ["control panel"] = "control",
        ["chrome"] = "chrome", ["edge"] = "msedge", ["firefox"] = "firefox", ["terminal"] = "wt",
    };

    public static OpenTarget? Find(string name)
    {
        if (Programs.TryGetValue(name, out var exe)) return new OpenTarget(exe, Title(name));
        if (Sites.TryGetValue(name, out var site)) return new OpenTarget("https://" + site, Title(name));
        // "open example dot com", or the recogniser's own "example.com".
        var host = name.Replace(" dot ", ".").Replace(" ", "");
        return System.Text.RegularExpressions.Regex.IsMatch(host, @"^[a-z0-9-]+(\.[a-z0-9-]+)*\.(com|org|net|io|co|edu|gov|dev|app|ai|uk|ca|de|fr)$")
            ? new OpenTarget("https://" + host, host) : null;
    }

    static string Title(string s) => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s);
}
