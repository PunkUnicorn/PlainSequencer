using PlainSequencer.Options;
using System;
using System.Security.Cryptography;

namespace PlainSequencer.Live
{
    /// <summary>
    /// Where the --live page is. Only ever on this computer, as a run's data is private
    /// </summary>
    public class LiveAddress
    {
        private LiveAddress(Uri uri) => Uri = uri;

        public Uri Uri { get; }

        /// <summary>The address's path, without a / at the end</summary>
        public string Path => Uri.AbsolutePath.TrimEnd('/');

        /// <summary>What a browser says it is asking for, which is without the port if that's http's usual one</summary>
        public string Host => Uri.Authority;

        /// <summary>What .NET calls the part of the address that it listens to</summary>
        public string Prefix => $"http://localhost:{Uri.Port}/";

        /// <summary>A port gets a random code as well, so that other programs on this computer can't guess the address. A whole address is used as it is</summary>
        /// <returns>Null if it is neither</returns>
        public static LiveAddress Parse(string live)
        {
            live = live?.Trim() ?? "";
            if (IsPort(live))
                live = $"http://localhost:{live}/{RandomNumberGenerator.GetHexString(16, lowercase: true)}";

            return Uri.TryCreate(live, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp && uri.Host == "localhost" && uri.Port > 0
                && uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0
                ? new LiveAddress(uri)
                : null;
        }

        /// <summary>What is wrong with the --live options, or null</summary>
        public static string FindProblem(ICommandLineOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.Live))
                return options.IsLiveNoOpen ? "--live-no-open needs --live too, such as --live 8080" : null;

            if (options.IsDrawRecipe)
                return "--live can't be used with --draw-recipe, as there is no run to watch. Use --html-file or --graph-file instead";

            if (Parse(options.Live) is null)
                return $"--live can't use {options.Live}. It can be a port, such as 8080, or a whole address, such as http://localhost:8080/my-run. It is only for this computer, so the address has to start with http://localhost";

            return options.IsLiveNoOpen && options.IsQuiet && string.IsNullOrWhiteSpace(options.ProgressFile) && IsPort(options.Live.Trim())
                ? "--live-no-open with --quiet would leave no way to find the page. Give --live a whole address, such as http://localhost:8080/my-run, or use --progress-file"
                : null;
        }

        private static bool IsPort(string live) => ushort.TryParse(live, System.Globalization.NumberStyles.None, null, out var port) && port > 0;
    }
}
