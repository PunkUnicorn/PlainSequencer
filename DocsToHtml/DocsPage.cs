using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DocsToHtml
{
    /// <summary>A link to one of the project's own files or headings that isn't there</summary>
    public class BrokenLinkException : Exception
    {
        public BrokenLinkException(string message) : base(message) { }
    }

    /// <summary>
    /// Turns the guides into one web page, which needs no other files. Everything in it comes from the Markdown, apart from the styles in DocsPage.html
    /// </summary>
    public static class DocsPage
    {
        private const string GitHub = "https://github.com/PunkUnicorn/PlainSequencer/blob/main/";

        /// <summary>In the order that they are on the page. The prefix stops two headings with the same words clashing</summary>
        private static readonly (string File, string Prefix)[] guides = { ("README.md", "guide-"), ("docs/steps.md", "steps-") };

        private static readonly MarkdownPipeline pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();

        /// <param name="folder">The project's, which has the README in it</param>
        public static string Make(string folder)
        {
            var documents = guides.Select(guide => (guide.File, guide.Prefix, Document: Markdown.Parse(File.ReadAllText(Path.Combine(folder, guide.File)), pipeline))).ToArray();
            var ids = documents.ToDictionary(guide => guide.File, guide => SetIds(guide.Document, guide.Prefix));

            var contents = new StringBuilder();
            var body = new StringBuilder();
            foreach (var (file, prefix, document) in documents)
            {
                foreach (var link in document.Descendants<LinkInline>())
                    link.Url = FindUrl(folder, file, link, ids);

                contents.Append(MakeContents(document));
                body.Append($"<section>\n{document.ToHtml(pipeline)}</section>\n");
            }

            // The comments only mark the examples for the tests
            return ReadTemplate()
                .Replace("<!--contents-->", contents.ToString())
                .Replace("<!--body-->", Regex.Replace(body.ToString(), @"<!-- example: .*? -->\s*", ""));
        }

        /// <returns>The id of each heading, by what GitHub calls it</returns>
        private static Dictionary<string, string> SetIds(MarkdownDocument document, string prefix)
        {
            var retval = new Dictionary<string, string>();
            foreach (var heading in document.Descendants<HeadingBlock>())
            {
                var name = Slug(TextOf(heading));
                var unique = name;
                for (var number = 1; retval.ContainsKey(unique); number++)
                    unique = $"{name}-{number}";

                retval[unique] = prefix + unique;
                heading.GetAttributes().Id = retval[unique];
            }
            return retval;
        }

        /// <summary>The same as GitHub makes, so that a link works in both</summary>
        private static string Slug(string heading) => Regex.Replace(heading.Trim().ToLowerInvariant(), @"[^\w\- ]", "").Replace(' ', '-');

        private static string TextOf(HeadingBlock heading) => string.Concat(heading.Inline.Descendants().Select(inline => inline switch
        {
            LiteralInline literal => literal.Content.ToString(),
            CodeInline code => code.Content,
            _ => ""
        }));

        /// <summary>A link within the guides goes to its place on the page, a picture becomes part of it, and any other file is on GitHub</summary>
        private static string FindUrl(string folder, string from, LinkInline link, Dictionary<string, Dictionary<string, string>> ids)
        {
            if (Regex.IsMatch(link.Url, "^[a-z]+:"))
                return link.Url;

            var parts = link.Url.Split('#', 2);
            var path = Uri.UnescapeDataString(parts[0].Split('?')[0]);
            var file = path.Length == 0 ? from : Path.GetRelativePath(folder, Path.Combine(folder, Path.GetDirectoryName(from), path)).Replace('\\', '/');
            if (!File.Exists(Path.Combine(folder, file)))
                throw new BrokenLinkException($"{from} links to {link.Url}, but there's no {file}");

            if (link.IsImage)
                return $"data:image/png;base64,{Convert.ToBase64String(File.ReadAllBytes(Path.Combine(folder, file)))}";

            if (!ids.TryGetValue(file, out var headings))
                return GitHub + Uri.EscapeDataString(file).Replace("%2F", "/");

            if (parts.Length == 1)
                return $"#{headings.Values.First()}";

            return headings.TryGetValue(parts[1], out var id) ? $"#{id}" : throw new BrokenLinkException($"{from} links to {link.Url}, but {file} has no heading for that");
        }

        private static string MakeContents(MarkdownDocument document)
        {
            var headings = document.Descendants<HeadingBlock>().ToArray();
            string Link(HeadingBlock heading) => $"<a href=\"#{heading.GetAttributes().Id}\">{WebUtility.HtmlEncode(TextOf(heading))}</a>";

            var retval = new StringBuilder($"<h2>{Link(headings[0])}</h2>\n<ul>\n");
            for (var i = 1; i < headings.Length; i++)
            {
                if (headings[i].Level != 2)
                    continue;

                var inside = headings.Skip(i + 1).TakeWhile(heading => heading.Level > 2).Where(heading => heading.Level == 3).ToArray();
                retval.Append(inside.Any()
                    ? $"<li><details><summary>{Link(headings[i])}</summary><ul>{string.Concat(inside.Select(heading => $"<li>{Link(heading)}</li>"))}</ul></details></li>\n"
                    : $"<li>{Link(headings[i])}</li>\n");
            }
            return retval.Append("</ul>\n").ToString();
        }

        private static string ReadTemplate()
        {
            using var reader = new StreamReader(typeof(DocsPage).Assembly.GetManifestResourceStream("DocsPage.html"));
            return reader.ReadToEnd();
        }
    }
}
