using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace T3Models
{
    internal sealed class Preferences
    {
        public bool Table { get; set; }
        public int Sort { get; set; }
        public List<string> Stars { get; set; }

        public Preferences() { Stars = new List<string>(); }

        static readonly string FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "T3 Code Models", "preferences.json");

        public static Preferences Read()
        {
            try
            {
                if (File.Exists(FileName) && new FileInfo(FileName).Length < 1048576)
                {
                    var p = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(FileName));
                    if (p != null && p.Stars != null && p.Sort >= 0 && p.Sort < Library.SortNames.Length) return p;
                }
            }
            catch (Exception) { }
            return new Preferences();
        }

        public bool Save()
        {
            string temp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllText(temp,new JavaScriptSerializer().Serialize(this));
                if (File.Exists(FileName)) File.Replace(temp,FileName,null);
                else File.Move(temp,FileName);
                return true;
            }
            catch (Exception) { return false; }
            finally { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }

    internal sealed class Entry
    {
        public Provider Source;
        public Model Model;
        public int Index;
        public string Key { get { return Source.Id.Length + ":" + Source.Id + Model.Id; } }
        public bool Ready { get { return Source.Enabled && Source.Status == "ready"; } }
        public string Status
        {
            get
            {
                if (Ready) return "Доступна";
                if (Source.Status == "unauthenticated") return "Нужен вход";
                if (Source.Status == "disabled" || !Source.Enabled) return "Отключена";
                return "Недоступна";
            }
        }
        public string Family
        {
            get
            {
                if (Model.Id.StartsWith("claude",StringComparison.OrdinalIgnoreCase)) return "claude";
                if (Model.Id.StartsWith("gemini",StringComparison.OrdinalIgnoreCase)) return "gemini";
                return Library.Brand(Source);
            }
        }
    }

    internal static class Library
    {
        public static readonly string[] SortNames = { "Сначала доступные", "По названию", "По провайдеру", "Больше уровней" };
        public static string Brand(Provider p)
        {
            return p.Driver == "claudeAgent" ? "claude" : p.Driver.ToLowerInvariant();
        }
        public static string Count(int n, string one, string few, string many)
        {
            return n + " " + (n % 100 >= 11 && n % 100 <= 14 ? many : n % 10 == 1 ? one :
                              n % 10 >= 2 && n % 10 <= 4 ? few : many);
        }
        public static List<Entry> All(Snapshot data)
        {
            return data.Providers.SelectMany(p => p.Models.Select((m,i) =>
                new Entry { Source=p, Model=m, Index=i })).ToList();
        }
        public static List<Entry> Select(List<Entry> all, Preferences prefs, string section, string query)
        {
            IEnumerable<Entry> q = all;
            if (section == "ready") q = q.Where(x => x.Ready);
            if (section == "star") q = q.Where(x => prefs.Stars.Contains(x.Key));
            if (section.StartsWith("p:")) q = q.Where(x => "p:" + x.Source.Id == section);
            foreach (var word in query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                q = q.Where(x => (x.Model.Name + " " + x.Model.Id + " " + x.Source.Name + " " + x.Source.Id)
                    .IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
            switch (prefs.Sort)
            {
                case 1: q = q.OrderBy(x => x.Model.Name,StringComparer.CurrentCultureIgnoreCase); break;
                case 2: q = q.OrderBy(x => x.Source.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Source.Id); break;
                case 3: q = q.OrderByDescending(x => x.Model.Reasoning.Count).ThenByDescending(x => x.Ready); break;
                // Keep each ready provider's own ranking visible at the top.
                default: q = q.OrderByDescending(x => x.Ready).ThenBy(x => x.Ready ? x.Index : 0); break;
            }
            return q.ToList();
        }
    }
}
