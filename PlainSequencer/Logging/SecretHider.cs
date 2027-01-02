using Newtonsoft.Json;
using PlainSequencer.Options;
using PlainSequencer.SequenceItemActions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security;
using System.Text.Encodings.Web;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// Replaces the values of secret --args wherever they are in some text. It can't know about a secret that is written in the recipe, or comes from a reply
    /// </summary>
    public class SecretHider
    {
        public const string Hidden = "(hidden)";

        private static readonly string[] secretEndings = { "key", "token", "secret", "password", "pwd", "auth", "credentials" };

        private readonly object addLock = new object();
        /// <summary>Replaced rather than changed, as something else can be using it</summary>
        private volatile string[] secrets = Array.Empty<string>();

        public SecretHider(ICommandLineOptions options) => Add(options);

        /// <summary>Also hides these args, such as those of a side run</summary>
        public void Add(ICommandLineOptions options)
        {
            var args = SequenceItemStatic.GetArgs(options) ?? new Dictionary<string, string>();
            var found = args
                .Where(arg => IsSecret(arg.Key) || (options.Hide?.Contains(arg.Key) ?? false))
                .Select(arg => arg.Value)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                // How it looks in a url, in a form, in xml, and in json, which can itself be inside json
                .SelectMany(value => new[] { value, Uri.EscapeDataString(value), UrlEncoder.Default.Encode(value), PutInUrl(value), WebUtility.UrlEncode(value), SecurityElement.Escape(value), InJson(value), InJson(InJson(value)) })
                .ToArray();

            lock (addLock)
            {
                // Each item of a fan out can have the same ones
                if (found.All(secrets.Contains))
                    return;

                // Longest first, so that a secret which is part of another doesn't leave the rest of it behind
                secrets = secrets.Concat(found).Distinct().OrderByDescending(value => value.Length).ToArray();
            }
        }

        public string Hide(string text) => secrets.Aggregate(text, (hidden, secret) => hidden?.Replace(secret, Hidden));

        private static bool IsSecret(string name) => secretEndings.Any(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase));

        /// <summary>As dotnet sends it if a template puts it straight in a url, which only escapes some of it. So an &lt; is, but an &amp; isn't</summary>
        private static string PutInUrl(string text) => Uri.TryCreate($"http://a/?{text}", UriKind.Absolute, out var url) ? $"{url.Query}{url.Fragment}"[1..] : text;

        private static string InJson(string text) => JsonConvert.ToString(text)[1..^1];
    }
}
