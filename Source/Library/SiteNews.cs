using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Oracle_Lite.Library
{
    /// <summary>
    /// Launcher 2.0: the real news posts from the Frostworn website (WordPress).
    /// First the public REST list of posts, and if that is ever turned off, the RSS feed.
    /// Nothing is made up: when the site cannot be reached the list is empty and the
    /// launcher hides its news cards.
    /// </summary>
    internal static class SiteNews
    {
        private const string PostsUrl = "https://frostworn.com/wp-json/wp/v2/posts?per_page=10&_fields=date,title,link,excerpt,content,_links,_embedded&_embed=wp:featuredmedia";
        private const string FeedUrl = "https://frostworn.com/feed/";

        internal class Post
        {
            public DateTime Date;
            public string Title;
            public string Link;
            public string Excerpt;
            public string Image;        // featured image (large size), null when the post has none

            /// <summary>"04 DEC" - the date in the style of the approved mockup.</summary>
            public string ShortDate => Date == DateTime.MinValue ? "" : Date.ToString("dd MMM", CultureInfo.InvariantCulture).ToUpperInvariant();
        }

        private static List<Post> cached;

        /// <summary>Newest first. Never throws; an empty list when the site is not reachable.</summary>
        public static async Task<List<Post>> LatestAsync()
        {
            if (cached != null && cached.Count > 0)
                return cached;

            List<Post> posts = await FromRestAsync().ConfigureAwait(false);
            if (posts.Count == 0)
                posts = await FromFeedAsync().ConfigureAwait(false);

            posts = posts.Where(p => !string.IsNullOrWhiteSpace(p.Title) && IsWebLink(p.Link))
                         .OrderByDescending(p => p.Date)
                         .ToList();
            if (posts.Count > 0)
                cached = posts;
            return posts;
        }

        private static async Task<string> GetAsync(string url)
        {
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("FrostwornLauncher");
                    HttpResponseMessage response = await http.GetAsync(url).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                        return null;
                    return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
            catch
            {
                return null;
            }
        }

        private static async Task<List<Post>> FromRestAsync()
        {
            var list = new List<Post>();
            try
            {
                string json = await GetAsync(PostsUrl).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json) || !json.TrimStart().StartsWith("["))
                    return list;

                foreach (JToken item in JArray.Parse(json))
                {
                    DateTime.TryParse((string)item["date"], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date);
                    list.Add(new Post
                    {
                        Date = date,
                        Title = Clean((string)item["title"]?["rendered"]),
                        Link = (string)item["link"],
                        Excerpt = Paragraphs((string)item["content"]?["rendered"]) ?? Clean((string)item["excerpt"]?["rendered"]),
                        Image = FeaturedImage(item),
                    });
                }
            }
            catch
            {
                list.Clear();
            }
            return list;
        }

        private static async Task<List<Post>> FromFeedAsync()
        {
            var list = new List<Post>();
            try
            {
                string xml = await GetAsync(FeedUrl).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(xml))
                    return list;

                foreach (XElement item in XDocument.Parse(xml).Descendants("item"))
                {
                    DateTime.TryParse((string)item.Element("pubDate"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime date);
                    list.Add(new Post
                    {
                        Date = date,
                        Title = Clean((string)item.Element("title")),
                        Link = (string)item.Element("link"),
                        Excerpt = Clean((string)item.Element("description")),
                    });
                }
            }
            catch
            {
                list.Clear();
            }
            return list;
        }

        private static string FeaturedImage(JToken item)
        {
            try
            {
                JToken media = item["_embedded"]?["wp:featuredmedia"]?[0];
                string url = (string)media?["media_details"]?["sizes"]?["large"]?["source_url"] ?? (string)media?["source_url"];
                return IsWebLink(url) && url.StartsWith("https://frostworn.com/", StringComparison.OrdinalIgnoreCase) ? url : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Launcher 2.0 (live test 06.12): the WordPress excerpt glues headings into the sentences ("is out today.
        /// Launcher 1.4.1 The Discord button…"). The text of the paragraphs only, about the first 60 words.
        /// </summary>
        private static string Paragraphs(string html)
        {
            if (string.IsNullOrEmpty(html))
                return null;
            var words = new List<string>();
            foreach (Match m in Regex.Matches(html, @"<p[^>]*>(.*?)</p>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                words.AddRange(Clean(m.Groups[1].Value).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
                if (words.Count >= 60)
                    break;
            }
            if (words.Count == 0)
                return null;
            return words.Count > 60 ? string.Join(" ", words.Take(60)) + " …" : string.Join(" ", words);
        }

        /// <summary>WordPress HTML -> plain text ("&#8217;", tags, "[&hellip;]").</summary>
        private static string Clean(string html)
        {
            if (string.IsNullOrEmpty(html))
                return "";
            string text = Regex.Replace(html, "<[^>]+>", " ");
            text = WebUtility.HtmlDecode(text);
            text = text.Replace("[…]", "…").Replace("[...]", "…");
            text = Regex.Replace(text, @"\s+", " ");
            return Regex.Replace(text, @" ([,.;:!?)])", "$1").Trim();   // "<strong>Legacy x5</strong>," left "x5 ,"
        }

        private static bool IsWebLink(string url)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out Uri uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        }
    }
}
