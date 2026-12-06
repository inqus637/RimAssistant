using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace RimAssistant.Tests
{
    /// <summary>
    /// Source-gate against the external RimWorld 1.6 fact (AGENTS.md §"Rules: the outer world"):
    /// <c>Verse.MapComponent</c> has NO virtual <c>GetGizmos()</c>. A custom method
    /// <c>GetGizmos()</c> in a <c>MapComponent</c> subclass compiles and is silently never
    /// called by the game — the "bottom-bar button" never appears without a single exception,
    /// silently and without a log. Buttons — <c>MainButtonDef</c> + own <c>MainButtonWorker</c>
    /// (<c>Defs/MainButtonDefs/*.xml</c>, <c>Source/UI/MainButtonWorker_AiChat.cs</c>).
    ///
    /// <c>Verse.GameComponent</c> DOES have a virtual <c>GetGizmos()</c> — it is a DIFFERENT base
    /// class, and all mod components are exactly GameComponent. The gate must distinguish bases:
    /// <c>GetGizmos</c> in a GameComponent subclass is legal and not flagged.
    ///
    /// The tests are static (the game is not launched), following <c>PerWorldStateGateTests</c>
    /// and <c>AuditRequiredIntArgumentGateTests</c>: regexes over source text,
    /// the allow-list is empty and only shrinks, an injection sample proves that the detector
    /// is real.
    /// </summary>
    public class MapComponentApiGuardTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");
        private static readonly string CoreDir = Path.Combine(SourceDir, "Core");
        private static readonly string TestsDir = Path.Combine(SourceDir, "RimAssistant.Tests");

        private const string RuleText =
            "Verse.MapComponent in RimWorld 1.6 has no virtual GetGizmos(): a custom " +
            "GetGizmos() in a MapComponent subclass compiles and is never called by the game " +
            "(the bottom-bar button silently never appears). Buttons — MainButtonDef + own worker.";

        /// <summary>
        /// Ratchet: MapComponent subclasses temporarily allowed to declare GetGizmos.
        /// The list must stay empty; every entry must match a real
        /// declaration (the GetGizmosAllowList_EveryEntryMustExistInCode test catches stale
        /// entries).
        /// </summary>
        private static readonly HashSet<string> GetGizmosAllowList =
            new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Names that are never a method return type.</summary>
        private static readonly HashSet<string> NonTypeKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "return", "yield", "if", "else", "while", "do", "for", "foreach", "in", "is", "as",
            "new", "lock", "using", "switch", "case", "break", "continue", "throw", "out", "ref",
            "in", "params", "get", "set", "value", "var", "const", "static", "public", "private",
            "protected", "internal", "override", "virtual", "abstract", "sealed", "partial",
            "extern", "unsafe", "async", "operator", "implicit", "explicit", "this", "base",
            "null", "true", "false", "default", "sizeof", "typeof", "checked", "unchecked",
            "stackalloc", "fixed", "where", "event", "from", "select", "let", "join",
        };

        private static readonly Regex ClassDeclaration = new Regex(
            @"\b(?:class|struct)\s+(?<name>[A-Za-z_][A-Za-z0-9_.]*)\s*(?:<[^{};]{0,300}>)?\s*(?::\s*(?<bases>[^{};]{0,800}))?",
            RegexOptions.Compiled);

        private static readonly Regex UsingAlias = new Regex(
            @"\busing\s+(?<alias>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*[^;=]*?(?<target>[A-Za-z_][A-Za-z0-9_.]*)\s*;",
            RegexOptions.Compiled);

        private static readonly Regex GizmoDeclaration = new Regex(
            @"(?<![\w.])(?<ret>[A-Za-z_][A-Za-z0-9_.]*(?:\s*<[^<>{};()]{0,120}>)?(?:\s*\[\s*\])?)\s+" +
            @"(?<name>GetGizmos)\s*(?:\(|=>|\{\s*get)",
            RegexOptions.Compiled);

        private static readonly Regex GameComponentDeclaration = new Regex(
            @"\b(?:class|struct)\s+[A-Za-z_][A-Za-z0-9_.]*\s*(?:<[^{};]{0,300}>)?\s*:\s*[^{};]*\bGameComponent\b",
            RegexOptions.Compiled);

        private static string FindRepoDir()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Source")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "Defs")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repo directory not found from " + AppContext.BaseDirectory);
        }

        #region detector

        private sealed class ClassInfo
        {
            public string Name;
            public string File;
            public int Line;
            public int DeclIndex;
            public int BodyStart;
            public int BodyEnd;
            public string Code;
            public List<string> Bases = new List<string>();
            public string BodyText;
        }

        /// <summary>
        /// Removes the content of comment lines/blocks and string literals, REPLACING it
        /// with spaces: indices and line breaks are preserved, so the found offset
        /// still gives the line number. Needed so the gate catches real declarations,
        /// and not a mention of the defect in an explanation or in XML doc.
        /// </summary>
        private static string StripCommentsAndLiterals(string text)
        {
            var sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];

                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        sb.Append(' ');
                        i++;
                    }
                    continue;
                }

                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    while (i < text.Length && !(text[i] == '*' && i + 1 < text.Length && text[i + 1] == '/'))
                    {
                        sb.Append(text[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                    if (i < text.Length)
                    {
                        sb.Append("  ");
                        i += 2;
                    }
                    continue;
                }

                if (c == '"')
                {
                    bool verbatim = sb.Length > 0 && sb[sb.Length - 1] == '@';
                    sb.Append(' ');
                    i++;
                    while (i < text.Length)
                    {
                        char d = text[i];
                        if (d == '\n')
                        {
                            sb.Append('\n');
                            i++;
                            continue;
                        }
                        if (!verbatim && d == '\\' && i + 1 < text.Length)
                        {
                            sb.Append("  ");
                            i += 2;
                            continue;
                        }
                        if (d == '"')
                        {
                            if (verbatim && i + 1 < text.Length && text[i + 1] == '"')
                            {
                                sb.Append("  ");
                                i += 2;
                                continue;
                            }
                            sb.Append('"');
                            i++;
                            break;
                        }
                        sb.Append(' ');
                        i++;
                    }
                    continue;
                }

                if (c == '\'')
                {
                    sb.Append(' ');
                    i++;
                    while (i < text.Length)
                    {
                        char d = text[i];
                        if (d == '\\' && i + 1 < text.Length)
                        {
                            sb.Append("  ");
                            i += 2;
                            continue;
                        }
                        if (d == '\'')
                        {
                            sb.Append('\'');
                            i++;
                            break;
                        }
                        sb.Append(' ');
                        i++;
                    }
                    continue;
                }

                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        private static int LineOfIndex(string text, int index)
        {
            int line = 1;
            for (int i = 0; i < index && i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                }
            }
            return line;
        }

        private static string FirstWord(string token)
        {
            token = token.Trim();
            int cut = token.Length;
            for (int i = 0; i < token.Length; i++)
            {
                if (token[i] == '<' || token[i] == '[' || token[i] == ' ')
                {
                    cut = i;
                    break;
                }
            }
            token = token.Substring(0, cut);
            int dot = token.LastIndexOf('.');
            return dot >= 0 ? token.Substring(dot + 1) : token;
        }

        /// <summary>List of base classes/interfaces split by commas outside angle brackets.</summary>
        private static List<string> SplitBaseList(string bases)
        {
            var parts = new List<string>();
            if (string.IsNullOrWhiteSpace(bases))
            {
                return parts;
            }

            int depth = 0;
            var current = new StringBuilder();
            foreach (char ch in bases)
            {
                if (ch == '<')
                {
                    depth++;
                }
                else if (ch == '>')
                {
                    depth--;
                }

                if (ch == ',' && depth <= 0)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                    continue;
                }
                current.Append(ch);
            }
            parts.Add(current.ToString());

            return parts
                .Select(p => FirstWord(p))
                .Where(p => p.Length > 0)
                .ToList();
        }

        /// <summary>
        /// All class/struct declarations of a file: name, base list (simple names),
        /// body bounds (by bracket balancing) and body text. Works on the flattened
        /// text where comments and literals are already removed.
        /// </summary>
        private static List<ClassInfo> ClassesOf(string path, string code)
        {
            var result = new List<ClassInfo>();
            foreach (Match m in ClassDeclaration.Matches(code))
            {
                int bodyStart = code.IndexOf('{', m.Index);
                int semicolon = code.IndexOf(';', m.Index);
                if (bodyStart < 0 || (semicolon >= 0 && semicolon < bodyStart))
                {
                    continue; // forward declaration / partial without body
                }

                int depth = 0;
                int bodyEnd = -1;
                for (int i = bodyStart; i < code.Length; i++)
                {
                    if (code[i] == '{')
                    {
                        depth++;
                    }
                    else if (code[i] == '}')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            bodyEnd = i;
                            break;
                        }
                    }
                }
                if (bodyEnd < 0)
                {
                    bodyEnd = code.Length - 1;
                }

                result.Add(new ClassInfo
                {
                    Name = m.Groups["name"].Value,
                    File = path,
                    Line = LineOfIndex(code, m.Index),
                    DeclIndex = m.Index,
                    BodyStart = bodyStart,
                    BodyEnd = bodyEnd,
                    Code = code,
                    Bases = SplitBaseList(m.Groups["bases"].Value),
                    BodyText = code.Substring(bodyStart, bodyEnd - bodyStart + 1),
                });
            }
            return result;
        }

        /// <summary>Production sources <c>Source/**</c>. The test project is excluded: defect lines
        /// are there deliberately (injection samples); the gate must not work on them.</summary>
        private static IEnumerable<string> ProductionSourceFiles(string root)
        {
            foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(file);
                string normalized = full.Replace(Path.DirectorySeparatorChar, '/');
                if (normalized.Contains("/obj/") || normalized.Contains("/bin/") ||
                    normalized.Contains("/RimAssistant.Tests/"))
                {
                    continue;
                }
                yield return full;
            }
        }

        private sealed class Model
        {
            public List<ClassInfo> All = new List<ClassInfo>();
            public HashSet<string> MapComponentAliases = new HashSet<string>(StringComparer.Ordinal);
        }

        private static Model LoadModel(IEnumerable<string> files)
        {
            var model = new Model();
            foreach (var file in files)
            {
                string code = StripCommentsAndLiterals(File.ReadAllText(file));
                foreach (Match a in UsingAlias.Matches(code))
                {
                    string target = a.Groups["target"].Value;
                    if (FirstWord(target).Equals("MapComponent", StringComparison.Ordinal) ||
                        target.EndsWith(".MapComponent", StringComparison.Ordinal))
                    {
                        model.MapComponentAliases.Add(a.Groups["alias"].Value);
                    }
                }
                model.All.AddRange(ClassesOf(file, code));
            }
            return model;
        }

        /// <summary>
        /// Transitive closure: MapComponent subclasses — including those inherited from
        /// an intermediate MapComponent subclass declared in the repository.
        /// </summary>
        private static List<ClassInfo> MapComponentSubclasses(Model model)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var cls in model.All)
                {
                    if (found.Contains(cls.Name))
                    {
                        continue;
                    }
                    bool isMapComponent = cls.Bases.Any(b =>
                        b.Equals("MapComponent", StringComparison.Ordinal) ||
                        model.MapComponentAliases.Contains(b) ||
                        found.Contains(b));
                    if (isMapComponent)
                    {
                        found.Add(cls.Name);
                        changed = true;
                    }
                }
            }

            return model.All.Where(c => found.Contains(c.Name)).ToList();
        }

        /// <summary>GetGizmos declarations inside the class body (not calls, not comments, not literals).</summary>
        private static List<string> GizmoDeclarations(ClassInfo cls)
        {
            var hits = new List<string>();
            foreach (Match m in GizmoDeclaration.Matches(cls.BodyText))
            {
                string ret = FirstWord(m.Groups["ret"].Value);
                if (NonTypeKeywords.Contains(ret))
                {
                    continue; // a call of the form "return GetGizmos();" / "in GetGizmos()"
                }

                int absolute = cls.BodyStart + m.Index;
                int line = LineOfIndex(cls.Code, absolute);
                string[] lines = File.ReadAllLines(cls.File);
                string text = line >= 1 && line <= lines.Length ? lines[line - 1].Trim() : m.Value.Trim();
                hits.Add(cls.File + ":" + line + ": " + text);
            }
            return hits;
        }

        private static List<string> Offenders(IEnumerable<ClassInfo> subclasses, HashSet<string> allowList)
        {
            var offenders = new List<string>();
            foreach (var cls in subclasses)
            {
                foreach (var hit in GizmoDeclarations(cls))
                {
                    string key = Path.GetFileName(cls.File) + ":" + cls.Name + ".GetGizmos";
                    if (allowList.Contains(key))
                    {
                        continue;
                    }
                    offenders.Add(cls.Name + " (MapComponent base) -> " + hit);
                }
            }
            return offenders;
        }

        #endregion

        #region production-code gates

        /// <summary>
        /// Main gate: no MapComponent subclass in Source/** declares GetGizmos.
        /// The scan must stay non-trivial: declared classes and mod components
        /// (GameComponent base) must be found — otherwise the gate is "green from emptiness".
        /// </summary>
        [Fact]
        public void MapComponentSubclasses_DoNotDeclare_GetGizmos()
        {
            var files = ProductionSourceFiles(SourceDir).ToList();
            Assert.NotEmpty(files);

            var model = LoadModel(files);
            Assert.NotEmpty(model.All);

            var gameComponents = model.All
                .Where(c => c.Bases.Contains("GameComponent", StringComparer.Ordinal))
                .Select(c => c.Name)
                .ToList();
            Assert.NotEmpty(gameComponents);

            var subclasses = MapComponentSubclasses(model);
            var offenders = Offenders(subclasses, GetGizmosAllowList);

            Assert.True(
                offenders.Count == 0,
                RuleText + "\nMapComponent subclasses in the repository: " +
                string.Join(", ", subclasses.Select(c => c.Name + " @ " + Path.GetFileName(c.File))) +
                "\nDead GetGizmos declarations:\n" + string.Join("\n", offenders) +
                "\nAllowed bases: GameComponent (has a virtual GetGizmos) — it is not flagged.");
        }

        /// <summary>
        /// Explicit pin of the current state: there are no MapComponent subclasses in the code at all, all
        /// mod components are GameComponent (their GetGizmos is virtual and works).
        /// The appearance of a deliberate MapComponent is an architecture change: then the pin is updated,
        /// and the test <see cref="MapComponentSubclasses_DoNotDeclare_GetGizmos"/> must remain
        /// green only without GetGizmos.
        /// </summary>
        [Fact]
        public void Source_HasNoMapComponentSubclasses_AllComponentsAreGameComponents()
        {
            var model = LoadModel(ProductionSourceFiles(SourceDir));
            var subclasses = MapComponentSubclasses(model);

            Assert.True(
                subclasses.Count == 0,
                "There were no MapComponent subclasses in Source/**: " + RuleText +
                "\nFound: " + string.Join(", ", subclasses.Select(c => c.Name + " @ " + c.File + ":" + c.Line)) +
                "\nIf MapComponent is needed deliberately — update this pin, GetGizmos in it is still " +
                "forbidden (buttons: Defs/MainButtonDefs/*.xml + own MainButtonWorker).");

            // GameComponent and MapComponent are DIFFERENT base classes: mod components must
            // be found exactly as GameComponent and not fall into the MapComponent selection.
            string[] expected =
            {
                "RimAssistant_GameComponent",
                "ConversationGameComponent",
                "ConstructionProjectsComponent",
                "AutomationsComponent",
            };

            var byName = model.All.ToLookup(c => c.Name, StringComparer.Ordinal);
            foreach (var name in expected)
            {
                var infos = byName[name].ToList();
                Assert.True(infos.Count > 0, "component not found in sources: " + name);
                Assert.Contains("GameComponent", infos.SelectMany(i => i.Bases));
                Assert.DoesNotContain(name, subclasses.Select(s => s.Name));
            }
        }

        /// <summary>
        /// Ratchet against allow-list growth: every entry must match a real
        /// dead declaration in production code (the pattern — AuditRequiredIntArgumentGateTests).
        /// </summary>
        [Fact]
        public void GetGizmosAllowList_EveryEntryMustExistInCode()
        {
            var model = LoadModel(ProductionSourceFiles(SourceDir));
            var live = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cls in MapComponentSubclasses(model))
            {
                foreach (var hit in GizmoDeclarations(cls))
                {
                    int colon = hit.IndexOf(':');
                    string file = colon > 0 ? hit.Substring(0, colon) : hit;
                    live.Add(Path.GetFileName(file) + ":" + cls.Name + ".GetGizmos");
                }
            }

            Assert.Empty(GetGizmosAllowList);
            foreach (var allowed in GetGizmosAllowList)
            {
                Assert.True(live.Contains(allowed),
                    "allow-list entry '" + allowed + "' no longer matches a declaration in the code — remove it");
            }
        }

        /// <summary>
        /// Alternative anchor: the mod button is done correctly — MainButtonDef in Defs and own
        /// MainButtonWorker. If someone "fixes" the gate above by deletion, this test will show
        /// that there are two working paths in the repository and it is not GetGizmos.
        /// </summary>
        [Fact]
        public void ModeButtons_Are_MainButtonDef_And_Worker_Not_Gizmos()
        {
            string worker = Path.Combine(SourceDir, "UI", "MainButtonWorker_AiChat.cs");
            Assert.True(File.Exists(worker), "expected own button worker: " + worker);
            string code = StripCommentsAndLiterals(File.ReadAllText(worker));
            Assert.Contains("MainButtonWorker", code);

            var defs = Directory.Exists(Path.Combine(RepoDir, "Defs", "MainButtonDefs"))
                ? Directory.GetFiles(Path.Combine(RepoDir, "Defs", "MainButtonDefs"), "*.xml")
                : new string[0];
            Assert.NotEmpty(defs);
            Assert.Contains(defs, d => File.ReadAllText(d).Contains("<MainButtonDef>"));
        }

        #endregion

        #region injection: proof that the detector is real

        /// <summary>
        /// Injection into a copy of a REAL repository file: <c>RimAssistant_GameComponent.cs</c>
        /// with the base replaced by <c>MapComponent</c> and an added <c>GetGizmos()</c>. The detector
        /// must find exactly this declaration (file:line) — and leave the original untouched.
        /// </summary>
        [Fact]
        public void Detector_FindsGetGizmos_InInjectedCopyOfRealGameComponent()
        {
            string real = Path.Combine(CoreDir, "RimAssistant_GameComponent.cs");
            Assert.True(File.Exists(real), "real source must exist: " + real);
            string original = File.ReadAllText(real);

            string injected = original
                .Replace("public class RimAssistant_GameComponent : GameComponent",
                         "public class RimAssistant_GameComponent : MapComponent")
                .Replace("        private string _cachedHotkeyStr;",
                         "        // external 1.6 trap: Verse.MapComponent has no virtual GetGizmos()\n" +
                         "        public IEnumerable<Gizmo> GetGizmos()\n" +
                         "        {\n" +
                         "            yield return new Command(\"AI chat\", \"open\", () => Window_AIChat.OpenOrFocus());\n" +
                         "        }\n\n" +
                         "        private string _cachedHotkeyStr;");

            Assert.True(injected.Contains(": MapComponent"), "the injection did not swap the base");
            Assert.True(injected.Contains("public IEnumerable<Gizmo> GetGizmos()"), "the injection did not add the method");

            string dir = Path.Combine(Path.GetTempPath(), "ra_mapcomponent_gate_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string copy = Path.Combine(dir, "RimAssistant_GameComponent.cs");
                File.WriteAllText(copy, injected);

                var model = LoadModel(new[] { copy });
                var subclasses = MapComponentSubclasses(model);
                var offenders = Offenders(subclasses, GetGizmosAllowList);

                Console.WriteLine("[MapComponentApiGuard] injection into a copy of " + Path.GetFileName(real));
                foreach (var o in offenders)
                {
                    Console.WriteLine("[MapComponentApiGuard] FOUND: " + o);
                }

                Assert.Single(subclasses);
                Assert.Equal("RimAssistant_GameComponent", subclasses[0].Name);
                Assert.Single(offenders);
                Assert.Contains(copy, offenders[0]);
                Assert.Contains("GetGizmos()", offenders[0]);
                Assert.DoesNotContain(RepoDir, offenders[0]);
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Shapes the detector must distinguish: a GetGizmos declaration in a
        /// MapComponent subclass — catch; a declaration in a GameComponent subclass, a base-method call,
        /// text mentioned in a comment/literal and just <c>new MapComponent()</c> — do not.
        /// </summary>
        [Fact]
        public void Detector_DistinguishesDeclarationFromCall_Comment_AndGameComponent()
        {
            string dir = Path.Combine(Path.GetTempPath(), "ra_mapcomponent_shapes_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "DeadMapComponent.cs"),
                    "using System.Collections.Generic;\n" +
                    "using Verse;\n" +
                    "namespace RimAssistant.Probe\n" +
                    "{\n" +
                    "    // discussion: GetGizmos() is not called here\n" +
                    "    public class DeadMapComponent : MapComponent\n" +
                    "    {\n" +
                    "        public IEnumerable<Gizmo> GetGizmos()\n" +
                    "        {\n" +
                    "            yield return null;\n" +
                    "        }\n" +
                    "    }\n" +
                    "}\n");

                File.WriteAllText(Path.Combine(dir, "AliasedMapComponent.cs"),
                    "using System;\n" +
                    "using MC = Verse.MapComponent;\n" +
                    "namespace RimAssistant.Probe\n" +
                    "{\n" +
                    "    public class AliasedMapComponent : MC\n" +
                    "    {\n" +
                    "        public override System.Collections.Generic.IEnumerable<Gizmo> GetGizmos() => new Gizmo[0];\n" +
                    "    }\n" +
                    "}\n");

                File.WriteAllText(Path.Combine(dir, "DerivedFromDerived.cs"),
                    "using System.Collections.Generic;\n" +
                    "using Verse;\n" +
                    "namespace RimAssistant.Probe\n" +
                    "{\n" +
                    "    public class BaseMapComp : MapComponent { }\n" +
                    "    public class DerivedFromDerived : BaseMapComp\n" +
                    "    {\n" +
                    "        private List<Gizmo> GetGizmos() => new List<Gizmo>();\n" +
                    "    }\n" +
                    "}\n");

                File.WriteAllText(Path.Combine(dir, "LegalGameComponent.cs"),
                    "using System;\n" +
                    "using System.Collections.Generic;\n" +
                    "using Verse;\n" +
                    "namespace RimAssistant.Probe\n" +
                    "{\n" +
                    "    public class LegalGameComponent : GameComponent\n" +
                    "    {\n" +
                    "        public override IEnumerable<Gizmo> GetGizmos()\n" +
                    "        {\n" +
                    "            foreach (var g in base.GetGizmos()) yield return g;\n" +
                    "            return;\n" +
                    "        }\n" +
                    "        private string S => \"GetGizmos() in a string literal\";\n" +
                    "        public void Caller() { var x = new LegalGameComponent(Game.Current); var y = this.S; }\n" +
                    "    }\n" +
                    "}\n");

                File.WriteAllText(Path.Combine(dir, "NotAClassAtAll.cs"),
                    "using System;\n" +
                    "using Verse;\n" +
                    "namespace RimAssistant.Probe\n" +
                    "{\n" +
                    "    public static class Helper\n" +
                    "    {\n" +
                    "        public static void Use() { var mc = new ThingComp(); Log.Message(\"MapComponent GetGizmos\"); }\n" +
                    "    }\n" +
                    "}\n");

                var model = LoadModel(Directory.GetFiles(dir, "*.cs"));
                var subclasses = MapComponentSubclasses(model);
                var offenders = Offenders(subclasses, GetGizmosAllowList);

                Console.WriteLine("[MapComponentApiGuard] injection shapes, found " + offenders.Count + ":");
                foreach (var o in offenders)
                {
                    Console.WriteLine("[MapComponentApiGuard]   " + o);
                }

                var flagged = subclasses
                    .Where(c => GizmoDeclarations(c).Count > 0)
                    .Select(c => c.Name)
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToList();

                Assert.Equal(
                    new[] { "AliasedMapComponent", "DeadMapComponent", "DerivedFromDerived" },
                    flagged);
                Assert.Equal(3, offenders.Count);

                // legal GameComponent, comment and string literal — outside the selection
                Assert.DoesNotContain("LegalGameComponent", subclasses.Select(s => s.Name));
                Assert.DoesNotContain("Helper", flagged);
                Assert.All(offenders, o => Assert.True(
                    o.Contains("GetGizmos", StringComparison.Ordinal),
                    "the report does not contain the dead method name: " + o));
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }

        #endregion
    }
}
