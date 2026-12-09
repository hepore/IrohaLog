using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace IrohaLog
{
    // 最小设置存储：%APPDATA%\IrohaLog\settings.tsv，一行一个 key=value
    internal static class Settings
    {
        private static string FileName()
        {
            return Path.Combine(Store.DataDir(), "settings.tsv");
        }

        public static Dictionary<string, string> Load()
        {
            Dictionary<string, string> map = new Dictionary<string, string>();
            string p = FileName();
            if (!File.Exists(p)) { return map; }
            string[] lines = File.ReadAllLines(p, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string l = lines[i];
                int eq = l.IndexOf('=');
                if (eq <= 0) { continue; }
                map[l.Substring(0, eq).Trim()] = l.Substring(eq + 1).Trim();
            }
            return map;
        }

        public static void Set(string key, string value)
        {
            Dictionary<string, string> map = Load();
            map[key] = value;
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in map)
            {
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append("\r\n");
            }
            File.WriteAllText(FileName(), sb.ToString(), new UTF8Encoding(false));
        }

        public static double Scale()
        {
            Dictionary<string, string> map = Load();
            string v;
            double d;
            if (map.TryGetValue("scale", out v) && double.TryParse(v, out d) && d >= 0.3 && d <= 2.0)
            {
                return d;
            }
            return 0.5; // 默认半尺寸：128px 宽，不挡事
        }
    }
}
