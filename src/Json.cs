using System;
using System.Collections.Generic;
#if MAC
using System.Linq;
using System.Text.Json;
#else
using System.Web.Script.Serialization;
#endif

namespace Bridge
{
    /// <summary>
    /// JSON for the settings file, Sunshine and Tailscale: .NET Framework's own serializer on Windows, .NET's on a Mac, with the
    /// same results (Parse: Dictionary&lt;string, object&gt;, object[], string, bool, numbers, null).
    /// </summary>
    public static class Json
    {
#if MAC
        public static object Parse(string text)
        {
            using (var doc = JsonDocument.Parse(text)) return Value(doc.RootElement);
        }

        static object Value(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    var d = new Dictionary<string, object>();
                    foreach (var p in e.EnumerateObject()) d[p.Name] = Value(p.Value);
                    return d;
                case JsonValueKind.Array: return e.EnumerateArray().Select(Value).ToArray();
                case JsonValueKind.String: return e.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number:
                    int i; long l;
                    return e.TryGetInt32(out i) ? i : e.TryGetInt64(out l) ? (object)l : e.GetDouble();
                default: return null;
            }
        }

        public static T Read<T>(string text) { return JsonSerializer.Deserialize<T>(text); }
        public static string Write(object o) { return JsonSerializer.Serialize(o); }
#else
        static JavaScriptSerializer New() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        public static object Parse(string text) { return New().DeserializeObject(text); }
        public static T Read<T>(string text) { return New().Deserialize<T>(text); }
        public static string Write(object o) { return New().Serialize(o); }
#endif
    }
}
