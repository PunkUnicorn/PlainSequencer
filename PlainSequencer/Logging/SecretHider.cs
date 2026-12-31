using Newtonsoft.Json;
using PlainSequencer.Options;
using PlainSequencer.SequenceItemActions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;

namespace PlainSequencer.Logging
{
    /// <summary>
    /// Replaces the values of secret --args wherever they are in some text. It can't know about a secret that is written in the script, or comes from a reply
    /// </summary>
    public class SecretHider
    {
        public const string Hidden = "(hidden)";

        private static readonly string[] secretEndings = { "key", "token", "secret", "password", "pwd", "auth", "credentials" };

        private readonly string[] secrets;

        public SecretHider(ICommandLineOptions options)
        {
            var args = SequenceItemStatic.GetArgs(options) ?? new Dictionary<string, string>();
            secrets = args
                .Where(arg => IsSecret(arg.Key) || (options.HtmlHide?.Contains(arg.Key) ?? false))
                .Select(arg => arg.Value)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                // How it looks in a url, and in json, which can itself be inside json
                .SelectMany(value => new[] { value, Uri.EscapeDataString(value), UrlEncoder.Default.Encode(value), InJson(value), InJson(InJson(value)) })
                .Distinct()
                // Longest first, so that a secret which is part of another doesn't leave the rest of it behind
                .OrderByDescending(value => value.Length)
                .ToArray();
        }

        public string Hide(string text) => secrets.Aggregate(text, (hidden, secret) => hidden?.Replace(secret, Hidden));

        private static bool IsSecret(string name) => secretEndings.Any(ending => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase));

        private static string InJson(string text) => JsonConvert.ToString(text)[1..^1];
    }
}
