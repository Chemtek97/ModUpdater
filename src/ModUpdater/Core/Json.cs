using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace ModUpdater.Core
{
    /// <summary>Kleine Helfer rund um JavaScriptSerializer (keine externen Abhängigkeiten).</summary>
    internal static class Json
    {
        private static JavaScriptSerializer Create()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        }

        public static object Parse(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            // BOM entfernen, falls vorhanden
            json = json.TrimStart('﻿');
            return Create().DeserializeObject(json);
        }

        public static string Serialize(object value)
        {
            return Create().Serialize(value);
        }

        public static Dictionary<string, object> Obj(object o)
        {
            return o as Dictionary<string, object>;
        }

        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string key)
        {
            return Get(d, key) as Dictionary<string, object>;
        }

        public static List<object> Arr(object o)
        {
            if (o == null || o is string || o is IDictionary) return null;
            if (o is IEnumerable e)
            {
                var list = new List<object>();
                foreach (var item in e) list.Add(item);
                return list;
            }
            return null;
        }

        public static List<object> Arr(Dictionary<string, object> d, string key)
        {
            return Arr(Get(d, key));
        }

        public static string Str(Dictionary<string, object> d, string key)
        {
            var v = Get(d, key);
            if (v == null) return null;
            if (v is string s) return s;
            if (v is IConvertible c && !(v is IDictionary)) return c.ToString(CultureInfo.InvariantCulture);
            return null;
        }

        public static long Long(Dictionary<string, object> d, string key, long fallback = 0)
        {
            var v = Get(d, key);
            if (v == null) return fallback;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        public static bool Bool(Dictionary<string, object> d, string key, bool fallback = false)
        {
            var v = Get(d, key);
            if (v is bool b) return b;
            if (v is string s && bool.TryParse(s, out var r)) return r;
            return fallback;
        }

        public static DateTime? Date(Dictionary<string, object> d, string key)
        {
            var s = Str(d, key);
            if (string.IsNullOrEmpty(s)) return null;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
                return dt;
            return null;
        }

        private static object Get(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            return d.TryGetValue(key, out var v) ? v : null;
        }
    }
}
