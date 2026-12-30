using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;

namespace DCL.Surgery
{
    // Languages. The program is written in Korean and compares Korean text in its logic and saves, so nothing inside changes:
    // every Korean text element on a watched panel is replaced by its translation just before it is drawn.
    // Resources/Languages/<code>.json holds { "strings": [ { "ko": "...", "to": "..." } ] }; {0}, {1} stand for values the program puts in.
    // To add a language: translate the "to" side of a copy of en.json and add a line to Languages below.
    // Command line: -surgeryLanguage <code>. The self-tests (every -...SelfTest, -surgeryGuidedWalk) read the Korean text and stay Korean.
    // -surgeryLanguageShots <folder> takes one picture per language.
    [DefaultExecutionOrder(32000)]
    public sealed class Localization : MonoBehaviour
    {
        public static readonly (string code, string name, SystemLanguage[] system, string[] fonts)[] Languages =
        {
            ("ko", "한국어", new[]{SystemLanguage.Korean}, new[]{"Apple SD Gothic Neo","Malgun Gothic","Noto Sans CJK KR"}),
            ("en", "English", new[]{SystemLanguage.English}, new string[0]),
            ("zh-Hans", "简体中文", new[]{SystemLanguage.ChineseSimplified,SystemLanguage.Chinese,SystemLanguage.ChineseTraditional}, new[]{"PingFang SC","Microsoft YaHei","Noto Sans CJK SC"}),
            ("ja", "日本語", new[]{SystemLanguage.Japanese}, new[]{"Hiragino Sans","Yu Gothic UI","Yu Gothic","Noto Sans CJK JP"}),
            ("es", "Español", new[]{SystemLanguage.Spanish}, new string[0]),
            ("fr", "Français", new[]{SystemLanguage.French}, new string[0]),
            ("de", "Deutsch", new[]{SystemLanguage.German}, new string[0]),
            ("pt-BR", "Português (Brasil)", new[]{SystemLanguage.Portuguese}, new string[0]),
            ("ru", "Русский", new[]{SystemLanguage.Russian}, new string[0]),
            ("ar", "العربية", new[]{SystemLanguage.Arabic}, new[]{"Geeza Pro","Segoe UI","Noto Sans Arabic"}),
            ("hi", "हिन्दी", new[]{SystemLanguage.Hindi}, new[]{"Kohinoor Devanagari","Devanagari Sangam MN","Nirmala UI","Noto Sans Devanagari"}),
        };
        static readonly string[] CommonFonts = { "Helvetica Neue", "Segoe UI", "Noto Sans", "Apple SD Gothic Neo", "Malgun Gothic", "Noto Sans CJK KR", "Arial Unicode MS", "Arial" };
        const string Key = "surgery.language";

        [Serializable] class Row { public string ko, to; }
        [Serializable] class Table { public Row[] strings; }
        struct Shown { public string source, text; }

        static Localization current; static string code; static bool audit; // -surgeryLanguageAudit <code>: the screen stays Korean, the log lists what that language lacks (for a self-test run)
        static readonly List<(VisualElement root, Font font)> roots = new List<(VisualElement, Font)>();
        static readonly Dictionary<string, string> exact = new Dictionary<string, string>(), cache = new Dictionary<string, string>();
        static readonly List<(Regex from, string to, int size)> patterns = new List<(Regex, string, int)>();
        static readonly List<string> longest = new List<string>();
        static readonly HashSet<string> missing = new HashSet<string>();
        static readonly Dictionary<TextElement, Shown> shown = new Dictionary<TextElement, Shown>();
        static readonly HashSet<IPanel> walked = new HashSet<IPanel>();

        public static string Code
        {
            get
            {
                if (code != null) return code;
                var args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, "-surgeryLanguage");
                int audited = Array.IndexOf(args, "-surgeryLanguageAudit");
                if (audited >= 0 && audited + 1 < args.Length && Index(args[audited + 1]) > 0) { audit = true; return code = args[audited + 1]; }
                if (Array.Exists(args, a => a.EndsWith("SelfTest", StringComparison.Ordinal) || a == "-surgeryGuidedWalk")) return code = "ko";
                if (i >= 0 && i + 1 < args.Length && Index(args[i + 1]) >= 0) return code = args[i + 1];
                string kept = PlayerPrefs.GetString(Key, ""); if (Index(kept) >= 0) return code = kept;
                foreach (var l in Languages) if (Array.IndexOf(l.system, Application.systemLanguage) >= 0) return code = l.code;
                return code = "en";
            }
        }
        static int Index(string c) => Array.FindIndex(Languages, l => l.code == c);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Clear() { current = null; code = null; roots.Clear(); exact.Clear(); cache.Clear(); patterns.Clear(); missing.Clear(); shown.Clear(); }

        // The panel of this element is shown in the chosen language from now on. Returns the font it was given; the caller owns it.
        public static Font Watch(VisualElement root)
        {
            if (current == null) { Load(); var host = new GameObject("Languages"); DontDestroyOnLoad(host); current = host.AddComponent<Localization>(); }
            var font = CreateFont(root); roots.RemoveAll(r => r.root == root); roots.Add((root, font)); return font;
        }
        static Font CreateFont(VisualElement root)
        {
            var names = new List<string>(Languages[Index(Code)].fonts); names.AddRange(CommonFonts);
            var font = Font.CreateDynamicFontFromOSFont(names.ToArray(), 16);
            if (font != null) { root.style.unityFont = font; root.style.unityFontDefinition = FontDefinition.FromFont(font); }
            // Joined and reordered letters need the text generator that shapes text.
            bool shaped = Code == "ar" || Code == "hi";
            root.style.unityTextGenerator = shaped ? TextGeneratorType.Advanced : TextGeneratorType.Standard;
            root.languageDirection = Code == "ar" ? LanguageDirection.RTL : LanguageDirection.LTR;
            root.EnableInClassList("translated", Code != "ko" && !audit); // longer words than Korean: SurgeryUI.uss gives them room
            return font;
        }
        public static void Choose(string language)
        {
            if (Index(language) < 0 || language == Code) return;
            code = language; if (shots == null) { PlayerPrefs.SetString(Key, language); PlayerPrefs.Save(); } Load();
            // ponytail: the font made at the start stays with its owner and this one lives until the program ends; a few switches per session.
            for (int i = 0; i < roots.Count; i++) if (roots[i].root.panel != null) roots[i] = (roots[i].root, CreateFont(roots[i].root));
            foreach (var pair in new List<KeyValuePair<TextElement, Shown>>(shown)) if (ReferenceEquals(pair.Key.text, pair.Value.text)) pair.Key.text = pair.Value.source;
            shown.Clear();
        }
        static void Load()
        {
            exact.Clear(); cache.Clear(); patterns.Clear(); missing.Clear(); if (Code == "ko") return;
            var file = Resources.Load<TextAsset>("Languages/" + Code); if (file == null) { Debug.LogError("DCL_LANGUAGE no file for " + Code); return; }
            foreach (var row in JsonUtility.FromJson<Table>(file.text).strings)
            {
                row.ko = row.ko.Replace('\u00A0', ' ');
                if (Regex.IsMatch(row.ko, @"\{\d\}")) patterns.Add((new Regex("^" + Regex.Replace(Regex.Escape(row.ko), @"\\\{\d}", "([\\s\\S]*?)") + "$", RegexOptions.CultureInvariant), row.to, Regex.Replace(row.ko, @"\{\d\}", "").Length));
                else exact[row.ko] = row.to;
            }
            longest.Clear(); foreach (string k in exact.Keys) if (k.Length > 3) longest.Add(k); longest.Sort((a, b) => b.Length.CompareTo(a.Length));
            patterns.Sort((a, b) => b.size.CompareTo(a.size));
            Debug.Log("DCL_LANGUAGE " + Code + " strings=" + exact.Count + " patterns=" + patterns.Count);
        }

        // -surgeryLanguageShots <folder>: one picture of the screen per language, then the program ends. For whoever checks a translation;
        // together with -surgeryPreviewStage <n> it shows that stage instead of the start page.
        static string shots;
        System.Collections.IEnumerator Start()
        {
            var args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, "-surgeryLanguageShots"); if (i < 0 || i + 1 >= args.Length) yield break;
            shots = args[i + 1]; System.IO.Directory.CreateDirectory(shots); yield return new WaitForSecondsRealtime(25);
            foreach (var l in Languages)
            {
                Choose(l.code); yield return new WaitForSecondsRealtime(1.5f);
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(shots, l.code + ".png")); yield return new WaitForSecondsRealtime(1);
            }
            Application.Quit();
        }

        static bool Letter(char c) => c >= '가' && c <= '힣';
        static bool Korean(string s) { foreach (char c in s) if (Letter(c)) return true; return false; }
        static readonly string[] Cuts = { "\n", ": ", ". ", " · ", ", ", " / ", "(", ")", "[", "] ", "<b>", "</b>", " " };
        public static string Translate(string s) => Translate(s, true);
        static string Translate(string s, bool whole)
        {
            if (Code == "ko" || string.IsNullOrEmpty(s) || !Korean(s)) return s;
            if (cache.TryGetValue(s, out var t)) return t;
            t = Find(s) ?? s; if (cache.Count > 8000) cache.Clear(); cache[s] = t; // values such as times and pressures make new texts all the time
            if (whole && Korean(t) && s != Languages[0].name && missing.Count < 500 && missing.Add(s)) Debug.Log("DCL_LANGUAGE_MISSING " + s.Replace("\n", "\\n"));
            return t;
        }
        static string Find(string s)
        {
            s = s.Replace('\u00A0', ' ');
            if (exact.TryGetValue(s, out var own)) return own;
            foreach (var p in patterns)
            {
                var m = p.from.Match(s); if (!m.Success) continue;
                string to = p.to; bool good = true;
                for (int i = 1; i < m.Groups.Count && good; i++) { string part = Translate(m.Groups[i].Value, false); good = !Korean(part); to = to.Replace("{" + (i - 1) + "}", part); }
                if (good) return to;
            }
            string core = s.Trim(); if (core.Length < s.Length) { int at = s.IndexOf(core, StringComparison.Ordinal); return s.Substring(0, at) + Translate(core, false) + s.Substring(at + core.Length); }
            // Sentences the program joins: the longest known beginning, then the rest.
            for (int n = s.Length - 1; n > 1; n--) if (exact.TryGetValue(s.Substring(0, n), out var head)) { string rest = Translate(s.Substring(n), false); if (!Korean(rest)) return head + rest; }
            // A known text somewhere in the middle, whole words only.
            foreach (string known in longest)
            {
                int at = known.Length < s.Length ? s.IndexOf(known, StringComparison.Ordinal) : -1, end = at + known.Length;
                if (at < 0 || at > 0 && Letter(s[at - 1]) && Letter(known[0]) || end < s.Length && Letter(s[end]) && Letter(known[known.Length - 1])) continue;
                string before = Translate(s.Substring(0, at), false), after = Translate(s.Substring(end), false);
                if (!Korean(before) && !Korean(after)) return before + exact[known] + after;
            }
            foreach (string cut in Cuts)
            {
                if (s.IndexOf(cut, StringComparison.Ordinal) < 0) continue;
                bool sentence = cut == ". "; var parts = sentence ? Regex.Split(s, "(?<=\\.) ") : s.Split(new[] { cut }, StringSplitOptions.None); bool good = true;
                for (int i = 0; i < parts.Length && (good || cut == "\n"); i++) { parts[i] = Translate(parts[i], false); good &= !Korean(parts[i]); }
                if (good || cut == "\n") return string.Join(sentence ? " " : cut, parts); // a line without a translation keeps only itself Korean
            }
            return null;
        }

        void LateUpdate()
        {
            if (Code == "ko") return;
            if (shown.Count > 4000) shown.Clear(); // elements that are gone
            walked.Clear(); for (int i = roots.Count - 1; i >= 0; i--) { var panel = roots[i].root.panel; if (panel != null && walked.Add(panel)) Walk(panel.visualTree); }
        }
        static void Walk(VisualElement e)
        {
            if (e is TextElement label)
            {
                string text = label.text;
                if (!string.IsNullOrEmpty(text) && !(shown.TryGetValue(label, out var last) && ReferenceEquals(last.text, text)) && !label.ClassListContains("language-name"))
                {
                    string to = Translate(text); if (!audit && !ReferenceEquals(to, text)) label.text = to;
                    shown[label] = new Shown { source = text, text = label.text };
                }
            }
            for (int i = 0; i < e.hierarchy.childCount; i++) Walk(e.hierarchy[i]);
        }

        // The control on the start page.
        public static DropdownField Picker()
        {
            var names = new List<string>(); foreach (var l in Languages) names.Add(l.name);
            var field = new DropdownField(names, Index(Code)) { name = "language" };
            field.schedule.Execute(() => field.SetValueWithoutNotify(Languages[Index(Code)].name)).Every(500);
            field.RegisterValueChangedCallback(e => { int i = names.IndexOf(e.newValue); if (i >= 0) Choose(Languages[i].code); });
            return field;
        }
    }
}
