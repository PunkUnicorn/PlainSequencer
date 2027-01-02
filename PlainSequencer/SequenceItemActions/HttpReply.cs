using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>What an http step's templates have as response. As json, such as in a python step's variables, it has the same names and values</summary>
    [JsonObject(NamingStrategyType = typeof(SnakeCaseNamingStrategy))]
    public class HttpReply
    {
        public int Status { get; init; }

        [JsonConverter(typeof(StringEnumConverter))]
        public HttpStatusCode StatusCode { get; init; }

        /// <summary>The names are in lower case</summary>
        public Dictionary<string, object> Headers { get; init; }

        public string ReasonPhrase { get; init; }
        public bool IsSuccessStatusCode { get; init; }
        public long ContentLength { get; init; }
        public object Content { get; init; }

        /// <summary>Not in the json, as it's full of dotnet's workings, and its headers can have a password</summary>
        [JsonIgnore]
        public HttpRequestMessage RequestMessage { get; init; }
    }
}
