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
    /// the zone identifier is <c>Zone.ID</c> from <c>Find.UniqueIDsManager.GetNextZoneID()</c>,
    /// the counter starts at <b>0</b>, and <c>Zone</c> has no <c>thingIDNumber</c>. Therefore
    /// <c>zone_id == 0</c> is a valid id of the first created zone, and any check of the form
    /// "id is truthy ⇒ the zone exists" loses the first zone: the tool silently answers "zone not
    /// found" for exactly one zone out of all.
    ///
    /// The gate scope: <c>Source/Tools/**</c>, <c>Source/Core/**</c> and <c>Source/Automations/**</c>
    /// — everywhere where a variable holds <c>Zone.ID</c>. In <c>Tools</c>/<c>Core</c> the argument
    /// <c>zone_id</c> comes from JSON and must be parsed by a presence flag
    /// (<c>hasZoneId</c> via <c>JTokenType.Null</c>) or <c>ToolArgs.TryGetInt</c>, not by
    /// comparing the value with zero. In <c>Automations</c> the id comes from the rule and may
    /// be absent, and absence is expressed by the sentinel <c>-1</c>
    /// (<c>PipelineRule.zoneId = -1</c>, pinned by <c>MissingZoneSentinel_InPipelineRule_IsMinusOne_NotZero</c>).
    ///
    /// The per-scope prohibition semantics is deliberately different, and this is no oversight:
    /// <list type="bullet">
    /// <item><description><b>everywhere</b> identifier truthiness is forbidden
    /// (<c>if (id)</c>, <c>!id</c>, <c>id &amp;&amp;/||</c>, <c>id ? … : …</c>) and comparison with zero
    /// as an absence sign (<c>== 0</c>, <c>!= 0</c>, <c>&gt; 0</c>, <c>&gt;= 1</c>):
    /// this is exactly what loses the first zone with <c>ID == 0</c>;</description></item>
    /// <item><description><b>the sign check</b> (<c>&lt; 0</c>, <c>&gt;= 0</c>) is allowed only
    /// in <c>Source/Automations/**</c> — there it is the correct sentinel idiom "no zone = -1",
    /// and the sentinel is pinned by a separate test. In <c>Tools</c>/<c>Core</c> the sign is forbidden too:
    /// absence there is expressed by a presence flag, and <c>&lt; 0</c>/<c>&gt;= 0</c> in these
    /// directories is future drift (a branch will appear where "no zone" is derived from the value).</description></item>
    /// </list>
    /// The scope is determined by the path segment <c>/Automations/</c> — a file copy in
    /// <c>&lt;temp&gt;/Automations/</c> is checked by the Automations rules; the sign injection
    /// tests are built on this.
    ///
    /// Zone identifier names are NOT hardcoded into a list: part of them is derived from the code itself.
    /// The static recognizer knows <c>zoneId</c>/<c>ZoneId</c>/<c>zone_id</c>/
    /// <c>parsedZoneId</c>/<c>resolvedZoneId</c>/<c>zoneIdVal</c> (and the JSON key <c>"zone_id"</c>,
    /// and the member <c>zone.ID</c>), but it is helpless against a short name like <c>zid</c>
    /// (<c>Source/Automations/AutomationTemplates.cs</c>). Such a name is proven by its participation
    /// in a zone lookup: comparison with <c>.ID</c> (<c>z.ID == zid</c>) or assignment to a field with
    /// a zone-id name (<c>template.source.zoneId = zid</c>). The non-emptiness of the derived set
    /// of names is pinned by the test <c>ZoneIdNames_AreDerivedFromCode_NotHardcoded</c>: otherwise
    /// the recognizer silently degrades to "I see nothing", and the gate turns green for nothing.
    /// Boolean flags <c>hasZoneId</c>, string wrappers <c>zoneIdErr</c>/<c>zoneIdStr</c> and
    /// indices <c>zoneIdx</c>/<c>zIdx</c> are NOT zone identifiers.
    ///
    /// Allowed idioms (not flagged): presence flag, <c>int?</c> + <c>HasValue</c>,
    /// <c>?? -1</c>, <c>FirstOrDefault(z =&gt; z.ID == id)</c>.
    ///
    /// Style — as in <c>PerWorldStateGateTests</c>/<c>AuditRequiredIntArgumentGateTests</c>:
    /// regexes over text, the allow-list is empty and only shrinks, an injection sample in a copy
    /// of a real file proves that the detector is real.
    /// </summary>
    public class ZoneIdSemanticsGuardTests
    {
        private static readonly string RepoDir = FindRepoDir();
        private static readonly string SourceDir = Path.Combine(RepoDir, "Source");
        private static readonly string ToolsDir = Path.Combine(SourceDir, "Tools");
        private static readonly string CoreDir = Path.Combine(SourceDir, "Core");
        private static readonly string AutomationsDir = Path.Combine(SourceDir, "Automations");

        private const string RuleText =
            "Zone.ID from Find.UniqueIDsManager.GetNextZoneID() starts at 0, Zone has no " +
            "thingIDNumber: zone_id == 0 is a valid id. Identifier truthiness and comparison " +
            "with zero are forbidden everywhere (Source/Tools, Source/Core, Source/Automations). " +
            "Absence of a zone in Source/Tools and Source/Core is expressed by a presence flag " +
            "(hasZoneId via JTokenType.Null) or int?/HasValue; in Source/Automations — " +
            "the sentinel -1, and only there the sign check (< 0, >= 0) is allowed.";

        /// <summary>
        /// Ratchet: files in the gate scope temporarily allowed a zone id trueness check.
        /// The list must stay empty and only shrink.
        /// </summary>
        private static readonly HashSet<string> ZoneIdTruthinessAllowList =
            new HashSet<string>(StringComparer.Ordinal);

        /// <summary>A path in the scope where "no zone" is expressed by the sentinel -1 (Source/Automations/**).</summary>
        private static bool IsSentinelScope(string path)
        {
            return path.Replace('\\', '/').IndexOf("/Automations/", StringComparison.Ordinal) >= 0;
        }

        private const string Name = @"[A-Za-z_][A-Za-z0-9_]*";

        /// <summary>if/while on zone id truthiness: <c>if (zoneId)</c>, <c>if (!zoneId)</c>.</summary>
        private static readonly Regex IfTruthy = new Regex(
            @"\b(?:if|while|elseif)\s*\(\s*!?\s*(?<id>" + Name + @")\s*\)", RegexOptions.Compiled);

        /// <summary>if/while with negation inside a compound condition: <c>if (!zoneId &amp;&amp; ...)</c>.</summary>
        private static readonly Regex IfNegated = new Regex(
            @"\b(?:if|while)\s*\(\s*!\s*(?<id>" + Name + @")\s*[)&|]", RegexOptions.Compiled);

        /// <summary>Negated operand: <c>!zoneId</c> (but not <c>!zoneId.HasValue</c> and not <c>!=</c>).</summary>
        private static readonly Regex NegatedOperand = new Regex(
            @"(?<![&|!])!\s*(?<id>" + Name + @")\s*(?=[^.\w(=!&|]|$)", RegexOptions.Compiled);

        /// <summary><c>&amp;&amp;</c>/<c>||</c> operand without an operator: <c>... &amp;&amp; zoneId)</c>.</summary>
        private static readonly Regex LogicalOperand = new Regex(
            @"(?:&&|\|\|)\s*!?\s*(?<id>" + Name + @")\s*(?=(?:&&|\|\||\)|;|$))", RegexOptions.Compiled);

        /// <summary>Ternary on id truthiness: <c>zoneId ? a : b</c> (not <c>?.</c> and not <c>??</c>).</summary>
        private static readonly Regex TernaryTruthy = new Regex(
            @"(?<id>" + Name + @")\s*\?(?![?.])", RegexOptions.Compiled);

        /// <summary>Comparison of the id with zero (either operand order).</summary>
        private static readonly Regex ZeroCompare = new Regex(
            @"(?<id>" + Name + @")\s*(?<op>==|!=|<=|>=|<|>)\s*0(?![0-9.])" +
            @"|(?<op2>==|!=|<=|>=|<|>)\s*0(?![0-9.])\s*(?<id2>" + Name + @")", RegexOptions.Compiled);

        /// <summary>"id at least one": <c>zoneId &gt;= 1</c>.</summary>
        private static readonly Regex AtLeastOne = new Regex(
            @"(?<id>" + Name + @")\s*>=\s*1(?![0-9.])", RegexOptions.Compiled);

        /// <summary>Zero <c>Nullable.Value</c>: <c>zoneId.Value == 0</c>.</summary>
        private static readonly Regex NullableValueZero = new Regex(
            @"(?<id>" + Name + @")\s*\.\s*Value\s*(?:\(\))?\s*(?<op>==|!=|<=|>=|<|>)\s*0(?![0-9.])",
            RegexOptions.Compiled);

        /// <summary>Comparison of <c>zone.ID</c> itself with zero.</summary>
        private static readonly Regex ZoneMemberZero = new Regex(
            @"(?<recv>[A-Za-z_][A-Za-z0-9_.]*)\s*\.\s*(?<prop>ID|Id)\s*(?<op>==|!=|<=|>=|<|>)\s*0(?![0-9.])",
            RegexOptions.Compiled);

        /// <summary>JSON argument key compared with 0 or "0" (on the comment-free line).</summary>
        private static readonly Regex JsonKeyZero = new Regex(
            @"\[\s*""(?:[a-z0-9_]*zone_?[iI]d)""\s*\][^;\n]*(?:==|!=|<=|>=|<|>)\s*(?:0(?![0-9.])|""0"")",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        #region zone identifier names: recognizer + derivation from code

        /// <summary>Any C# identifier of a file (for passing through the name recognizer).</summary>
        private static readonly Regex IdentifierToken = new Regex(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);

        /// <summary>Integer declaration: <c>int x = …</c>, <c>out int zid</c>, <c>int? x</c>, <c>foreach (int i : …)</c>.</summary>
        private static readonly Regex IntDeclaration = new Regex(
            @"\bint\??\s+(?<n>[A-Za-z_][A-Za-z0-9_]*)\b", RegexOptions.Compiled);

        /// <summary>
        /// Names per file: <see cref="All"/> — what the detector must operate on,
        /// <see cref="Derived"/> — those the static name recognizer does not know,
        /// but derives from participation in a zone lookup (their non-emptiness is pinned by a test).
        /// </summary>
        private sealed class NameSet
        {
            public HashSet<string> All;
            public HashSet<string> Derived;
        }

        private static readonly Dictionary<string, NameSet> NameSetCache =
            new Dictionary<string, NameSet>(StringComparer.Ordinal);

        private static readonly object NameSetLock = new object();

        /// <summary>
        /// Zone identifier name candidate by name shape: filters out loop counters
        /// (<c>i</c>, <c>n</c>), indices (<c>zIdx</c>, <c>zoneIdx</c> — a position, not an id) and
        /// wrappers (<c>zoneIdErr</c>, <c>zoneIdStr</c>). The decision "this is a zone id" is made
        /// by participation in a zone lookup (<see cref="ParticipatesInZoneLookup"/>), not by this rule.
        /// </summary>
        private static bool IsCandidateZoneName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length == 1)
            {
                return false;
            }
            if (Regex.IsMatch(
                    name,
                    @"^(?:i|j|k|l|m|n|o|p|q|s|t|u|v|w|x|y|z|idx|ix|iy|pos|cnt|count|total|sum|len|size|num|number|index|step|off|offset|tick|dt)$",
                    RegexOptions.IgnoreCase))
            {
                return false;
            }
            if (Regex.IsMatch(name, @"(?:[iI]dx|[iI]ndex|[cC]ount|[lL]en|[sS]ize|[nN]um)$"))
            {
                return false;
            }
            if (Regex.IsMatch(name, @"^(?:has|hasNo|no|missing|is|can|ok|should|allow)_?[zZ]one", RegexOptions.IgnoreCase))
            {
                return false;
            }
            if (Regex.IsMatch(name, @"(?:err|error|str|string|text|json|key|label|name)$", RegexOptions.IgnoreCase))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Proof that a name is a zone identifier: it participates in a zone lookup.
        /// Two honest shapes (no more invention allowed — a third shape would be guessing):
        /// comparison with <c>.ID</c> in either order and assignment to a field/property with a zone-id name.
        /// </summary>
        private static bool ParticipatesInZoneLookup(string code, string name)
        {
            string n = Regex.Escape(name);
            if (Regex.IsMatch(code, @"\b" + n + @"\s*(?:==|!=)\s*[A-Za-z_][A-Za-z0-9_.]*\.ID\b"))
            {
                return true;
            }
            if (Regex.IsMatch(code, @"\.ID\s*(?:==|!=)\s*" + n + @"\b"))
            {
                return true;
            }
            if (Regex.IsMatch(code, @"\b[A-Za-z0-9_]*[zZ]one_?[iI]d[A-Za-z0-9_]*\s*=(?!=)\s*" + n + @"\b"))
            {
                return true;
            }
            return false;
        }

        /// <summary>Zone identifier names in a file (path cache: injected copies have unique paths).</summary>
        private static NameSet ZoneIdNamesIn(string path)
        {
            lock (NameSetLock)
            {
                NameSet cached;
                if (NameSetCache.TryGetValue(path, out cached))
                {
                    return cached;
                }
            }

            string code = Strip(File.ReadAllText(path), keepLiterals: false);

            var all = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in IdentifierToken.Matches(code))
            {
                if (IsZoneIdentifierName(m.Value))
                {
                    all.Add(m.Value);
                }
            }

            var staticNames = new HashSet<string>(all, StringComparer.Ordinal);
            var derived = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in IntDeclaration.Matches(code))
            {
                string name = m.Groups["n"].Value;
                if (staticNames.Contains(name) || derived.Contains(name) || !IsCandidateZoneName(name))
                {
                    continue;
                }
                if (ParticipatesInZoneLookup(code, name))
                {
                    derived.Add(name);
                    all.Add(name);
                }
            }

            var set = new NameSet { All = all, Derived = derived };
            lock (NameSetLock)
            {
                NameSetCache[path] = set;
            }
            return set;
        }

        /// <summary>The same rules for a single sample line (used by the detector Theory checks).</summary>
        private static HashSet<string> ZoneIdNamesInSample(string codeSample)
        {
            var all = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in IdentifierToken.Matches(codeSample))
            {
                if (IsZoneIdentifierName(m.Value))
                {
                    all.Add(m.Value);
                }
            }
            foreach (Match m in IntDeclaration.Matches(codeSample))
            {
                string name = m.Groups["n"].Value;
                if (!all.Contains(name) && IsCandidateZoneName(name) && ParticipatesInZoneLookup(codeSample, name))
                {
                    all.Add(name);
                }
            }
            return all;
        }

        #endregion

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

        /// <summary>
        /// Comment content and (when <paramref name="keepLiterals"/> = false) string
        /// literals are replaced with spaces: indices and line breaks are preserved, so the
        /// offset still gives the line number. The gate catches real checks, not the text
        /// explaining a defect and not an identifier inside <c>$"... {zoneId} ..."</c>.
        /// </summary>
        private static string Strip(string text, bool keepLiterals)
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
                    sb.Append(keepLiterals ? '"' : ' ');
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
                            sb.Append(keepLiterals ? text.Substring(i, 2) : "  ");
                            i += 2;
                            continue;
                        }
                        if (d == '"')
                        {
                            if (verbatim && i + 1 < text.Length && text[i + 1] == '"')
                            {
                                sb.Append(keepLiterals ? "\"\"" : "  ");
                                i += 2;
                                continue;
                            }
                            sb.Append('"');
                            i++;
                            break;
                        }
                        sb.Append(keepLiterals ? d : ' ');
                        i++;
                    }
                    continue;
                }

                if (c == '\'')
                {
                    sb.Append('\'');
                    i++;
                    while (i < text.Length)
                    {
                        char d = text[i];
                        if (d == '\\' && i + 1 < text.Length)
                        {
                            sb.Append(keepLiterals ? text.Substring(i, 2) : "  ");
                            i += 2;
                            continue;
                        }
                        if (d == '\'')
                        {
                            sb.Append('\'');
                            i++;
                            break;
                        }
                        sb.Append(keepLiterals ? d : ' ');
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

        /// <summary>
        /// Zone identifier: zoneId / ZoneId / zone_id / ZoneID / parsedZoneId /
        /// resolvedZoneId / zoneIdVal / PipelineRule.source.zoneId. Boolean presence flags
        /// (hasZoneId), string wrappers (zoneIdErr, zoneIdStr), lists (zoneIds) and
        /// indices (zoneIdx) are NOT zone identifiers.
        /// </summary>
        private static bool IsZoneIdentifierName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            if (Regex.IsMatch(name, @"^(?:has|hasNo|no|missing|is|can|ok|should|allow)_?[zZ]one", RegexOptions.IgnoreCase))
            {
                return false;
            }
            Match m = Regex.Match(name, @"^(?:[A-Za-z0-9_]*[zZ]one)_?[iI][dD](?<suffix>.*)$");
            if (!m.Success)
            {
                return false;
            }

            string suffix = m.Groups["suffix"].Value;
            if (suffix.Length == 0)
            {
                return true;
            }
            return !Regex.IsMatch(
                suffix,
                @"^(?:s|es|x|idx|index|err|error|str|string|text|label|json|key|list|name|names)$",
                RegexOptions.IgnoreCase);
        }

        /// <summary>Receiver of the form <c>zone.ID</c> / <c>zg.ID</c> / <c>stockpile.ID</c>.</summary>
        private static bool IsZoneReceiverName(string dottedName)
        {
            if (string.IsNullOrEmpty(dottedName))
            {
                return false;
            }
            int dot = dottedName.LastIndexOf('.');
            string last = dot >= 0 ? dottedName.Substring(dot + 1) : dottedName;
            if (last.IndexOf("zone", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            switch (last)
            {
                case "z":
                case "zg":
                case "zn":
                case "zone":
                case "stockpile":
                case "pile":
                    return true;
                default:
                    return false;
            }
        }

        private static string LastSegment(string dottedName)
        {
            int dot = dottedName.LastIndexOf('.');
            return dot >= 0 ? dottedName.Substring(dot + 1) : dottedName;
        }

        /// <summary>
        /// One code line across all zone id trueness check shapes. An empty list means no checks.
        /// <paramref name="codeLine"/> — the line without comments and literals,
        /// <paramref name="rawLine"/> — the line without comments but with literals (for the JSON key),
        /// <paramref name="sentinelScope"/> — the Source/Automations/** scope where "no zone" = -1
        /// and the sign check (<c>&lt; 0</c>, <c>&gt;= 0</c>) is allowed; outside it the check is forbidden,
        /// <paramref name="idNames"/> — the zone identifier names of this file (see <see cref="ZoneIdNamesIn"/>).
        /// </summary>
        private static List<string> ViolationsInLine(
            string codeLine, string rawLine, bool sentinelScope, ICollection<string> idNames)
        {
            var found = new List<string>();

            void Add(string id, string why)
            {
                if (idNames.Contains(id))
                {
                    found.Add(why + " (identifier '" + id + "')");
                }
            }

            foreach (Match m in IfTruthy.Matches(codeLine))
            {
                Add(m.Groups["id"].Value, "zone identifier truthiness in a condition");
            }
            foreach (Match m in IfNegated.Matches(codeLine))
            {
                Add(m.Groups["id"].Value, "negation of the zone identifier in a condition");
            }
            foreach (Match m in NegatedOperand.Matches(codeLine))
            {
                Add(m.Groups["id"].Value, "negation of the zone identifier");
            }
            foreach (Match m in LogicalOperand.Matches(codeLine))
            {
                Add(m.Groups["id"].Value, "zone identifier as a logical operand");
            }
            foreach (Match m in TernaryTruthy.Matches(codeLine))
            {
                Add(m.Groups["id"].Value, "zone identifier as a ternary condition");
            }
            foreach (Match m in ZeroCompare.Matches(codeLine))
            {
                string id = m.Groups["id"].Success ? m.Groups["id"].Value : m.Groups["id2"].Value;
                string op = m.Groups["op"].Success ? m.Groups["op"].Value : m.Groups["op2"].Value;
                if (op == ">=" || op == "<")
                {
                    // Sign check — the sentinel idiom "no zone = -1". It is legal exactly where
                    // the sentinel exists (Source/Automations/**); in Tools/Core absence is
                    // expressed by a presence flag, and such a check is future drift.
                    if (!sentinelScope)
                    {
                        Add(id, "zone identifier sign check ('" + op + " 0') outside Source/Automations — " +
                                "absence is expressed here by a presence flag");
                    }
                    continue;
                }
                Add(id, "zone identifier compared with zero ('" + op + " 0')");
            }
            foreach (Match m in AtLeastOne.Matches(codeLine))
            {
                Add(m.Groups["id"].Value, "the 'id >= 1' requirement rejects the first zone");
            }
            foreach (Match m in NullableValueZero.Matches(codeLine))
            {
                Add(m.Groups["id"].Value, "Nullable.Value of the zone identifier compared with zero");
            }
            foreach (Match m in ZoneMemberZero.Matches(codeLine))
            {
                string op = m.Groups["op"].Value;
                bool signOnly = op == ">=" || op == "<";
                if (IsZoneReceiverName(m.Groups["recv"].Value) && !(signOnly && sentinelScope))
                {
                    found.Add("zone.ID compared with zero ('." + m.Groups["prop"].Value + " " +
                              op + " 0') (receiver '" + LastSegment(m.Groups["recv"].Value) + "')");
                }
            }
            foreach (Match m in JsonKeyZero.Matches(rawLine))
            {
                found.Add("the zone argument JSON key compared with 0");
            }

            return found;
        }

        /// <summary>All zone id trueness checks in a file: "path:line: text (detail)".</summary>
        private static List<string> FindViolations(string path)
        {
            string text = File.ReadAllText(path);
            string noLiterals = Strip(text, keepLiterals: false);
            string noComments = Strip(text, keepLiterals: true);

            string[] codeLines = noLiterals.Split('\n');
            string[] rawLines = noComments.Split('\n');

            bool sentinelScope = IsSentinelScope(path);
            ICollection<string> idNames = ZoneIdNamesIn(path).All;

            var hits = new List<string>();
            for (int i = 0; i < codeLines.Length; i++)
            {
                string codeLine = codeLines[i].Trim();
                if (codeLine.Length == 0)
                {
                    continue;
                }
                string rawLine = i < rawLines.Length ? rawLines[i].Trim() : codeLine;

                foreach (var why in ViolationsInLine(codeLine, rawLine, sentinelScope, idNames))
                {
                    string original = i < rawLines.Length ? rawLines[i].Trim() : codeLine;
                    hits.Add(path + ":" + (i + 1) + ": " + original + "  ==>  " + why);
                }
            }
            return hits;
        }

        private static IEnumerable<string> ScanFiles()
        {
            foreach (var root in ScanRoots())
            {
                Assert.True(Directory.Exists(root), "the gate scope directory must exist: " + root);
                foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
                {
                    string normalized = Path.GetFullPath(file).Replace(Path.DirectorySeparatorChar, '/');
                    if (normalized.Contains("/obj/") || normalized.Contains("/bin/"))
                    {
                        continue;
                    }
                    yield return Path.GetFullPath(file);
                }
            }
        }

        #endregion

        #region production-code gates

        /// <summary>
        /// Main gate: in Source/Tools/**, Source/Core/** and Source/Automations/** there are
        /// no zone identifier trueness checks and no comparison of it with zero as an absence sign;
        /// the sign check is allowed only in Source/Automations/** (sentinel -1).
        /// The scan must be non-trivial: scope files and zone id usages in them
        /// must be found, and per root separately.
        /// </summary>
        [Fact]
        public void ZoneId_ZeroIsLegitimate_NoTruthinessCheck()
        {
            var files = ScanFiles().ToList();
            Assert.True(files.Count > 10, "the gate scope is empty — the scan is broken: " + string.Join(", ", ScanRoots()));

            var offenders = new List<string>();
            var perRoot = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int filesTouchingZoneId = 0;
            foreach (var file in files)
            {
                string text = File.ReadAllText(file);
                bool touchesZoneId = ZoneIdNamesIn(file).All.Count > 0 || Regex.IsMatch(text, @"\.ID\b");
                if (touchesZoneId)
                {
                    filesTouchingZoneId++;
                }

                string root = ScanRoots().FirstOrDefault(r =>
                    file.StartsWith(Path.GetFullPath(r), StringComparison.Ordinal));
                if (root != null)
                {
                    int seen;
                    perRoot.TryGetValue(Path.GetFileName(root), out seen);
                    perRoot[Path.GetFileName(root)] = seen + 1;
                }

                foreach (var hit in FindViolations(file))
                {
                    string key = Path.GetFileName(file);
                    if (ZoneIdTruthinessAllowList.Contains(key))
                    {
                        continue;
                    }
                    offenders.Add(hit);
                }
            }

            Assert.True(filesTouchingZoneId > 0,
                "no file in the gate scope mentions a zone identifier — the gate is green from emptiness");
            foreach (var root in ScanRoots())
            {
                string name = Path.GetFileName(root);
                int count;
                perRoot.TryGetValue(name, out count);
                Assert.True(count > 0, "no file scanned any gate scope root: " + root);
            }
            Console.WriteLine("[ZoneIdSemantics] files per scope root: " +
                              string.Join(", ", perRoot.Select(kv => kv.Key + "=" + kv.Value)) +
                              ", of them touching a zone identifier: " + filesTouchingZoneId);

            Assert.True(
                offenders.Count == 0,
                RuleText + "\nFound checks of the form \"id is truthy ⇒ the zone exists\":\n" + string.Join("\n", offenders) +
                "\nAllowed idioms: presence flag hasZoneId (JTokenType.Null), " +
                "ToolArgs.TryGetInt, int? + HasValue, ?? -1, FirstOrDefault(z => z.ID == id); " +
                "the sign check (< 0, >= 0) — only in Source/Automations/**.");
        }

        private static string[] ScanRoots()
        {
            return new[] { ToolsDir, CoreDir, AutomationsDir };
        }

        /// <summary>
        /// Ratchet against allow-list growth: an entry without a real offender must be removed
        /// (the pattern — AuditRequiredIntArgumentGateTests.SourceGate_AllowList_EveryEntryMustExistInCode).
        /// </summary>
        [Fact]
        public void ZoneIdTruthinessAllowList_MustStayEmpty_AndEachEntryMustExistInCode()
        {
            var live = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in ScanFiles())
            {
                foreach (var hit in FindViolations(file))
                {
                    live.Add(Path.GetFileName(file));
                }
            }

            Assert.Empty(ZoneIdTruthinessAllowList);
            foreach (var allowed in ZoneIdTruthinessAllowList)
            {
                Assert.True(live.Contains(allowed),
                    "allow-list entry '" + allowed + "' no longer matches a check in the code — remove it");
            }
        }

        /// <summary>
        /// Positive anchor: the <c>zone_id</c> argument in tools is read only
        /// via <c>ToolArgs.TryGetInt</c> (strict Integer) — i.e. the argument's absence is learned from
        /// its presence, not from the id value. Plus <c>IntOr(..., 0)</c> for zone_id
        /// is forbidden (the value 0 is a legitimate id, not "not set").
        /// </summary>
        [Fact]
        public void ZoneIdArgument_IsReadByTryGetInt_NotByValueHeuristic()
        {
            var readers = new List<string>();
            foreach (var file in Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                if (!Regex.IsMatch(text, @"\[\s*""zone_id""\s*\]"))
                {
                    continue;
                }

                string name = Path.GetFileName(file);
                readers.Add(name);
                Assert.True(
                    text.Contains("TryGetInt(args, \"zone_id\"") ||
                    text.Contains("TryGetInt(args,\"zone_id\""),
                    name + " reads args[\"zone_id\"] bypassing ToolArgs.TryGetInt: the argument's absence " +
                    "cannot be derived from the id value (zone_id == 0 is a legitimate id)");
                Assert.False(Regex.IsMatch(text, @"IntOr\s*\([^)]*""zone_id""[^)]*\)"),
                    name + ": ToolArgs.IntOr for zone_id is forbidden — the default 0 coincides with the real id of the first zone");
            }

            Assert.NotEmpty(readers);
            Console.WriteLine("[ZoneIdSemantics] zone_id argument read via TryGetInt: " +
                              string.Join(", ", readers.OrderBy(r => r, StringComparer.Ordinal)));
        }

        /// <summary>
        /// The argument schema must not reject the first zone: <c>minimum</c> for <c>zone_id</c>
        /// cannot be greater than zero.
        /// </summary>
        [Fact]
        public void ZoneIdSchema_HasNoMinimumAboveZero()
        {
            int schemas = 0;
            foreach (var file in Directory.GetFiles(ToolsDir, "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(text, @"zone_id\s*=\s*new\s*\{"))
                {
                    schemas++;
                    int depth = 0;
                    int start = m.Index + m.Length - 1;
                    int end = -1;
                    for (int i = start; i < text.Length; i++)
                    {
                        if (text[i] == '{')
                        {
                            depth++;
                        }
                        else if (text[i] == '}')
                        {
                            depth--;
                            if (depth == 0)
                            {
                                end = i;
                                break;
                            }
                        }
                    }
                    string block = end > start ? text.Substring(start, end - start + 1) : text.Substring(start);

                    foreach (Match min in Regex.Matches(block, @"minimum\s*=\s*(?<v>\d+)"))
                    {
                        Assert.True(
                            int.Parse(min.Groups["v"].Value) <= 0,
                            Path.GetFileName(file) + ": the zone_id schema has minimum=" + min.Groups["v"].Value +
                            " — this rejects the first zone (Zone.ID starts at 0)");
                    }

                    Assert.False(Regex.IsMatch(block, @"maximum\s*=\s*0"),
                        Path.GetFileName(file) + ": the zone_id schema has maximum=0");
                }
            }

            Assert.True(schemas > 0, "no zone_id schema found — the anchor is green from emptiness");
            Console.WriteLine("[ZoneIdSemantics] zone_id schemas without minimum>0: " + schemas);
        }

        /// <summary>
        /// The "no zone" sentinel must be <b>-1</b>, not 0: automation rules have no zone id
        /// by default, and a default of 0 would mean "the first zone of the map".
        /// </summary>
        [Fact]
        public void MissingZoneSentinel_InPipelineRule_IsMinusOne_NotZero()
        {
            string path = Path.Combine(AutomationsDir, "PipelineRule.cs");
            Assert.True(File.Exists(path), "expected " + path);
            string code = Strip(File.ReadAllText(path), keepLiterals: false);

            Assert.Contains("public int zoneId = -1;", code);
            Assert.DoesNotContain("public int zoneId = 0;", code);
            Assert.DoesNotContain("public int zoneId;", code);

            foreach (var file in Directory.GetFiles(AutomationsDir, "*.cs", SearchOption.AllDirectories))
            {
                string text = Strip(File.ReadAllText(file), keepLiterals: false);
                foreach (Match m in Regex.Matches(text, @"int\s+zone\w*_?[iI]d\w*\s*=\s*(?<v>-?\d+)\s*;"))
                {
                    Assert.False(
                        m.Groups["v"].Value == "0",
                        Path.GetFileName(file) + ": the local zone sentinel is initialized to zero — 0 is a legitimate Zone.ID");
                }
            }
        }

        /// <summary>
        /// Anti-degradation of the name recognizer: part of the zone identifier names is not hardcoded but
        /// derived from the code by participation in a zone lookup. The short name <c>zid</c>
        /// (<c>Source/Automations/AutomationTemplates.cs</c>: <c>int.TryParse(zoneIdStr, out int zid)</c>,
        /// then <c>template.source.zoneId = zid;</c>) is not recognized by the static recognizer —
        /// if the derivation stops working, the derived name set will empty, and the gate will start
        /// turning green while seeing nothing. The test must notice this.
        /// </summary>
        [Fact]
        public void ZoneIdNames_AreDerivedFromCode_NotHardcoded()
        {
            Assert.False(
                IsZoneIdentifierName("zid"),
                "the static recognizer must not recognize 'zid': otherwise the non-emptiness of the derived " +
                "set proves nothing, and the name would end up in a permanent list");

            var derivedNames = new SortedSet<string>(StringComparer.Ordinal);
            var staticNames = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var file in ScanFiles())
            {
                var set = ZoneIdNamesIn(file);
                foreach (var name in set.Derived)
                {
                    derivedNames.Add(name);
                }
                foreach (var name in set.All)
                {
                    if (!set.Derived.Contains(name))
                    {
                        staticNames.Add(name);
                    }
                }
            }

            string templates = Path.Combine(AutomationsDir, "AutomationTemplates.cs");
            Assert.True(File.Exists(templates), "expected " + templates);
            Assert.Contains("zid", ZoneIdNamesIn(templates).Derived);

            Assert.NotEmpty(derivedNames);
            Assert.Contains("zid", derivedNames);
            Assert.Contains("zoneId", staticNames);
            Assert.Contains("ZoneId", staticNames);

            // an index is a position, not an identifier: a derived name must not become one
            foreach (var file in ScanFiles())
            {
                foreach (var name in ZoneIdNamesIn(file).Derived)
                {
                    Assert.False(
                        Regex.IsMatch(name, @"(?:[iI]dx|[iI]ndex)$"),
                        "a derived name is an index, not a zone id: " + name + " (" + Path.GetFileName(file) + ")");
                }
            }

            Console.WriteLine("[ZoneIdSemantics] zone id names: by the recognizer " + staticNames.Count +
                              " (" + string.Join(", ", staticNames) + "), derived from code " +
                              derivedNames.Count + " (" + string.Join(", ", derivedNames) + ")");
        }

        #endregion

        #region injection: proof that the detector is real

        /// <summary>Shapes that must be flagged in every scope — both in Tools/Core and in Automations.</summary>
        private static readonly string[] ForbiddenShapes =
        {
            "if (zoneId) { zone = FindZone(zoneId); }",
            "if (!zoneId) { return JsonConvert.SerializeObject(new { error = \"zone not found\" }); }",
            "while (zoneId) { zoneId--; }",
            "if (zoneId <= 0) { return Error(\"zone_id must be positive\"); }",
            "if (zone_id == 0) { return Error(\"no zone\"); }",
            "return zoneId > 0 && map.zoneManager.AllZones.Any(z => z.ID == zoneId);",
            "if (hasZoneId && zoneId != 0) { target = zones.Find(z => z.ID == zoneId); }",
            "if (zoneId >= 1) { target = zones.Find(z => z.ID == zoneId); }",
            "Zone zone = zoneId ? map.zoneManager.AllZones.Find(z => z.ID == zoneId) : null;",
            "if (zoneId.HasValue && zoneId.Value == 0) { return Error(\"no zone\"); }",
            "if (zone.ID == 0) { return Error(\"no zone\"); }",
            "if (!zoneId && destCell.IsValid) { return Error(\"no zone\"); }",
            "return zones.Where(z => z.ID != 0).ToList();",
            "if (args[\"zone_id\"] != null && args[\"zone_id\"].Value<int>() == 0) { return Error(\"no zone\"); }",
            "if (srcObj[\"zone_id\"] != null && srcObj[\"zone_id\"].ToString() == \"0\") { return Error(\"no zone\"); }",
            "var hit = zones.Find(z => z.ID == zoneId); return hit == null || !zoneId;",
        };

        /// <summary>Correct idioms of this code — must not be flagged in any scope.</summary>
        private static readonly string[] AllowedShapes =
        {
            "bool hasZoneId = args[\"zone_id\"] != null && args[\"zone_id\"].Type != JTokenType.Null;",
            "if (hasZoneId) { if (!ToolArgs.TryGetInt(args, \"zone_id\", out zoneId, out string zoneIdErr)) { return Error(zoneIdErr); } }",
            "int zoneId = rule.source?.zoneId ?? -1;",
            "return zone != null && zone.ID == zoneId;",
            "if (zoneId.HasValue) { targetStockpile = map.zoneManager?.AllZones?.OfType<Zone_Stockpile>().FirstOrDefault(z => z.ID == zoneId.Value); }",
            "if (!hasZoneId && !hasPoint) { return JsonConvert.SerializeObject(new { error = \"provide exactly one of point or zone_id\" }); }",
            "zone_id = stockpile.ID,",
            "return $\"delete_zone with zone_id {zoneId} or move the site away from the zone\";",
            "int? resolvedZoneId = targetStockpile?.ID; if (!resolvedZoneId.HasValue && destCell.IsValid) { return null; }",
            "if (z.ID != zoneId) { continue; }",
            "return \" · zone #\" + zoneId + \" not found (zone_missing)\";",
            "if (zoneIdErr != null) { return Error(zoneIdErr); }",
            "if (zoneIds == null || zoneIds.Count == 0) { return Error(\"empty\"); }",
            "// zoneId == 0 here only in an explanatory comment",
            "Log.Warning(\"[RimAssistant] zone_id 0 is a legitimate identifier of the first zone\");",
        };

        /// <summary>
        /// The zone identifier sign check — the only case where the scope decides everything:
        /// in <c>Source/Automations/**</c> it is a legal sentinel idiom ("no zone" = -1, see
        /// <see cref="MissingZoneSentinel_InPipelineRule_IsMinusOne_NotZero"/>), in
        /// <c>Source/Tools/**</c> and <c>Source/Core/**</c> it is future drift and must be flagged.
        /// </summary>
        private static readonly string[] SignCheckShapes =
        {
            "if (zoneId < 0) { return Error(\"no zone\"); }",
            "if (zoneId >= 0) { target = zones.Find(z => z.ID == zoneId); }",
            "Zone zone = (zoneId >= 0 && map.zoneManager?.AllZones != null) ? map.zoneManager.AllZones.Find(z => z.ID == zoneId) : null;",
            "while (zoneId >= 0) { zoneId--; }",
            "return zoneId < 0 ? null : map.zoneManager.AllZones.Find(z => z.ID == zoneId);",
        };

        [Theory]
        [MemberData(nameof(ForbiddenShapeData))]
        public void Detector_FlagsTruthinessShape(string line)
        {
            var hits = ViolationsInSample(line, sentinelScope: false);
            Assert.True(hits.Count > 0, "the detector did not see a trueness check: " + line);
            Assert.True(
                ViolationsInSample(line, sentinelScope: true).Count > 0,
                "this shape is forbidden in both scopes — the Automations leniency must not let it pass: " + line);
        }

        [Theory]
        [MemberData(nameof(AllowedShapeData))]
        public void Detector_Keeps_CorrectIdioms(string line)
        {
            var hits = ViolationsInSample(line);
            Assert.True(hits.Count == 0, "false positive on a correct idiom: " + line +
                                         "\n  " + string.Join("\n  ", hits));
        }

        /// <summary>Outside Source/Automations the zone identifier sign check is forbidden.</summary>
        [Theory]
        [MemberData(nameof(SignCheckData))]
        public void Detector_FlagsSignCheck_OutsideAutomations(string line)
        {
            var hits = ViolationsInSample(line, sentinelScope: false);
            Assert.True(hits.Count > 0,
                "the sign check outside Source/Automations must be flagged (absence there is a presence flag): " + line);
        }

        /// <summary>In Source/Automations the same shape is a legal sentinel idiom, no false positives.</summary>
        [Theory]
        [MemberData(nameof(SignCheckData))]
        public void Detector_KeepsSignCheck_InAutomations(string line)
        {
            var hits = ViolationsInSample(line, sentinelScope: true);
            Assert.True(hits.Count == 0,
                "the Source/Automations sentinel idiom ('no zone' = -1) must not be flagged: " + line +
                "\n  " + string.Join("\n  ", hits));
        }

        public static IEnumerable<object[]> ForbiddenShapeData()
        {
            return ForbiddenShapes.Select(s => new object[] { s });
        }

        public static IEnumerable<object[]> AllowedShapeData()
        {
            return AllowedShapes.Select(s => new object[] { s });
        }

        public static IEnumerable<object[]> SignCheckData()
        {
            return SignCheckShapes.Select(s => new object[] { s });
        }

        private static List<string> ViolationsInSample(string line, bool sentinelScope = false)
        {
            string code = Strip(line, keepLiterals: false).Trim();
            string raw = Strip(line, keepLiterals: true).Trim();
            return ViolationsInLine(code, raw, sentinelScope, ZoneIdNamesInSample(code));
        }

        /// <summary>
        /// Injection into a copy of a REAL tool: a plausible check is added
        /// in <c>UpdateStockpileTool.cs</c>: "zone_id must be positive". The detector must find
        /// it in the copy with the exact file:line and text — and leave the original untouched.
        /// </summary>
        [Fact]
        public void Detector_FindsViolation_InInjectedCopyOfRealTool()
        {
            string real = Path.Combine(ToolsDir, "UpdateStockpileTool.cs");
            Assert.True(File.Exists(real), "real source must exist: " + real);
            string original = File.ReadAllText(real);

            string anchor = "                return JsonConvert.SerializeObject(new { error = zoneIdErr });";
            Assert.Contains(anchor, original);
            string injected = original.Replace(
                anchor,
                anchor + "\n" +
                "            // typical mistake: 0 is the legitimate id of the first zone\n" +
                "            if (zoneId <= 0)\n" +
                "            {\n" +
                "                return JsonConvert.SerializeObject(new { error = \"zone_id must be positive\" });\n" +
                "            }");

            string dir = Path.Combine(Path.GetTempPath(), "ra_zoneid_gate_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string copy = Path.Combine(dir, "UpdateStockpileTool.cs");
                File.WriteAllText(copy, injected);

                var hits = FindViolations(copy);

                Console.WriteLine("[ZoneIdSemantics] injection into a copy of " + Path.GetFileName(real) + ", found " + hits.Count + ":");
                foreach (var h in hits)
                {
                    Console.WriteLine("[ZoneIdSemantics] FOUND: " + h);
                }

                Assert.NotEmpty(hits);
                Assert.All(hits, h => Assert.True(
                    h.StartsWith(copy + ":", StringComparison.Ordinal) && !h.Contains(RepoDir),
                    "the offender must belong to the copy: " + h));

                string injectedHit = hits.First(h => h.Contains("zoneId <= 0", StringComparison.Ordinal));
                int lineNo = int.Parse(injectedHit.Split(':')[1]);
                string[] injectedLines = File.ReadAllLines(copy);
                Assert.True(
                    injectedLines[lineNo - 1].Contains("if (zoneId <= 0)", StringComparison.Ordinal),
                    "the offender's line number is wrong: " + injectedHit + " -> " + injectedLines[lineNo - 1]);

                // the original in the repository stays clean
                Assert.Empty(FindViolations(real));
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Injection into a copy of a REAL rules file (<c>Source/Automations/SelectorRegistry.cs</c>):
        /// identifier truthiness and comparison with zero must be found with the exact file:line —
        /// the sign leniency of this scope does not extend to them.
        /// </summary>
        [Fact]
        public void Detector_FindsViolation_InInjectedCopyOfRealAutomation()
        {
            string real = Path.Combine(AutomationsDir, "SelectorRegistry.cs");
            Assert.True(File.Exists(real), "real source must exist: " + real);
            string original = File.ReadAllText(real);

            const string Anchor = "                int zoneId = rule.source?.zoneId ?? -1;";
            Assert.Contains(Anchor, original);
            string injected = original.Replace(
                Anchor,
                Anchor + "\n" +
                "                if (zoneId)\n" +
                "                {\n" +
                "                    return result;\n" +
                "                }\n" +
                "                if (zoneId == 0)\n" +
                "                {\n" +
                "                    return result;\n" +
                "                }");

            string dir = Path.Combine(Path.GetTempPath(), "ra_zoneid_gate_" + Guid.NewGuid().ToString("N"));
            try
            {
                // the Automations subdirectory so the copy is checked by its scope rules
                string copy = InjectedCopy(dir, "Automations", real, injected);
                Assert.True(IsSentinelScope(copy), "the copy must land in the sentinel scope: " + copy);

                var hits = FindViolations(copy);
                Console.WriteLine("[ZoneIdSemantics] injection into a copy of " + Path.GetFileName(real) +
                                  ", found " + hits.Count + ":");
                foreach (var h in hits)
                {
                    Console.WriteLine("[ZoneIdSemantics] FOUND: " + h);
                }

                AssertHit(hits, copy, "if (zoneId)");
                AssertHit(hits, copy, "if (zoneId == 0)");
                Assert.Empty(FindViolations(real));
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }

        /// <summary>
        /// The only shape where the scope decides everything: <c>zoneId &lt; 0</c>. Found in a copy of a real
        /// tool (Source/Tools), not found in a copy of a real rules file
        /// (Source/Automations), and neither copy produces a single extra offender.
        /// </summary>
        [Fact]
        public void Detector_SignCheck_IsScopedToAutomationsOnly()
        {
            const string Shape = "            if (zoneId < 0)\n            {\n                return null;\n            }";

            string realTool = Path.Combine(ToolsDir, "UpdateStockpileTool.cs");
            string realAuto = Path.Combine(AutomationsDir, "AutomationsComponent.cs");
            Assert.True(File.Exists(realTool), "real source must exist: " + realTool);
            Assert.True(File.Exists(realAuto), "real source must exist: " + realAuto);

            const string AnchorTool = "                return JsonConvert.SerializeObject(new { error = zoneIdErr });";
            const string AnchorAuto = "            int zoneId = rule.source?.zoneId ?? -1;";
            string originalTool = File.ReadAllText(realTool);
            string originalAuto = File.ReadAllText(realAuto);
            Assert.Contains(AnchorTool, originalTool);
            Assert.Contains(AnchorAuto, originalAuto);

            string dir = Path.Combine(Path.GetTempPath(), "ra_zoneid_scope_" + Guid.NewGuid().ToString("N"));
            try
            {
                string copyTool = InjectedCopy(dir, "Tools", realTool,
                    originalTool.Replace(AnchorTool, AnchorTool + "\n" + Shape));
                string copyAuto = InjectedCopy(dir, "Automations", realAuto,
                    originalAuto.Replace(AnchorAuto, AnchorAuto + "\n" + Shape));
                Assert.True(
                    IsSentinelScope(copyAuto) && !IsSentinelScope(copyTool),
                    "the scope detection is broken: " + copyAuto + " / " + copyTool);

                var hitsTool = FindViolations(copyTool);
                var hitsAuto = FindViolations(copyAuto);
                Console.WriteLine("[ZoneIdSemantics] 'zoneId < 0': in Tools -> offenders " + hitsTool.Count +
                                  ", in Automations -> " + hitsAuto.Count);

                Assert.Single(hitsTool);
                AssertHit(hitsTool, copyTool, "if (zoneId < 0)");
                Assert.Empty(hitsAuto);

                Assert.Empty(FindViolations(realTool));
                Assert.Empty(FindViolations(realAuto));
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }

        /// <summary>
        /// Injection into a copy of a real file where the zone id lives in the short name <c>zid</c>:
        /// the gate must find it precisely because the name is derived from participation in a zone lookup,
        /// and not because it is hardcoded in a list.
        /// </summary>
        [Fact]
        public void Detector_FindsViolation_ThroughDerivedName_zid()
        {
            string real = Path.Combine(AutomationsDir, "AutomationTemplates.cs");
            Assert.True(File.Exists(real), "real source must exist: " + real);
            string original = File.ReadAllText(real);

            const string Anchor = "                    template.source.zoneId = zid;";
            Assert.Contains(Anchor, original);
            string injected = original.Replace(
                Anchor,
                Anchor + "\n" +
                "                    if (zid == 0)\n" +
                "                    {\n" +
                "                        return;\n" +
                "                    }");

            string dir = Path.Combine(Path.GetTempPath(), "ra_zoneid_zid_" + Guid.NewGuid().ToString("N"));
            try
            {
                string copy = InjectedCopy(dir, "Automations", real, injected);
                Assert.Contains("zid", ZoneIdNamesIn(copy).Derived);

                var hits = FindViolations(copy);
                Console.WriteLine("[ZoneIdSemantics] injection by the derived name 'zid', found " + hits.Count + ":");
                foreach (var h in hits)
                {
                    Console.WriteLine("[ZoneIdSemantics] FOUND: " + h);
                }

                Assert.Single(hits);
                AssertHit(hits, copy, "if (zid == 0)");
                Assert.Empty(FindViolations(real));
            }
            finally
            {
                try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
            }
        }

        /// <summary>A copy of a real file in the subdirectory that defines the check scope.</summary>
        private static string InjectedCopy(string dir, string scopeDirName, string realPath, string injected)
        {
            string target = Path.Combine(dir, scopeDirName);
            Directory.CreateDirectory(target);
            string copy = Path.Combine(target, Path.GetFileName(realPath));
            File.WriteAllText(copy, injected);
            return copy;
        }

        /// <summary>The offender must belong to the copy, contain the snippet and point at the correct line.</summary>
        private static void AssertHit(List<string> hits, string copy, string snippet)
        {
            var matches = hits.Where(h => h.Contains(snippet, StringComparison.Ordinal)).ToList();
            Assert.True(matches.Count > 0,
                "expected an offender with snippet '" + snippet + "', found " + hits.Count + ": " +
                string.Join(" | ", hits));

            string hit = matches[0];
            Assert.True(hit.StartsWith(copy + ":", StringComparison.Ordinal),
                "the offender must belong to the copy: " + hit);

            int lineNo = int.Parse(hit.Split(':')[1]);
            string[] lines = File.ReadAllLines(copy);
            Assert.True(lines[lineNo - 1].Contains(snippet, StringComparison.Ordinal),
                "the offender's line number is wrong: " + hit + " -> " + lines[lineNo - 1]);
        }

        #endregion
    }
}
