using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace IrohaLog
{
    internal class Record
    {
        public string Day;
        public DateTime Started;
        public string Project;
        public int Seconds;
        public string Note;
    }

    // 最小持久化：%APPDATA%\IrohaLog\records.tsv
    // 真实版本换成 SQLite（见 docs/SPEC.md 第 4 节），原型先用纯文本。
    internal static class Store
    {
        public static string DataDir()
        {
            string d = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "IrohaLog");
            if (!Directory.Exists(d)) { Directory.CreateDirectory(d); }
            return d;
        }

        private static string FileName()
        {
            return Path.Combine(DataDir(), "records.tsv");
        }

        // 日界 04:00：凌晨 1 点做的事算前一天
        public static string DayKey(DateTime t)
        {
            if (t.Hour < 4) { return t.AddDays(-1).ToString("yyyy-MM-dd"); }
            return t.ToString("yyyy-MM-dd");
        }

        public static List<Record> Load()
        {
            List<Record> list = new List<Record>();
            string p = FileName();
            if (!File.Exists(p)) { return list; }
            string[] lines = File.ReadAllLines(p, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) { continue; }
                string[] f = line.Split('\t');
                if (f.Length < 4) { continue; }
                Record r = new Record();
                r.Day = f[0];
                DateTime dt;
                if (DateTime.TryParse(f[1], out dt)) { r.Started = dt; }
                r.Project = f[2];
                int sec;
                int.TryParse(f[3], out sec);
                r.Seconds = sec;
                if (f.Length > 4 && f[4].Length > 0)
                {
                    try { r.Note = Uri.UnescapeDataString(f[4]); }
                    catch { r.Note = f[4]; }
                }
                else { r.Note = ""; }
                list.Add(r);
            }
            return list;
        }

        public static void Append(Record r)
        {
            string note = r.Note == null ? "" : r.Note;
            string line = r.Day + "\t"
                        + r.Started.ToString("yyyy-MM-dd HH:mm:ss") + "\t"
                        + r.Project + "\t"
                        + r.Seconds + "\t"
                        + Uri.EscapeDataString(note);
            File.AppendAllText(FileName(), line + "\r\n", new UTF8Encoding(false));
        }
    }
}
