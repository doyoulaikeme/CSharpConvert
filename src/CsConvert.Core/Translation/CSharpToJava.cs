using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CsConvert.Translation
{
    public class TranspileResult
    {
        public string Code { get; set; }
        public bool Confident { get; set; }
        public List<string> Issues { get; set; } = new List<string>();
    }

    /// <summary>
    /// 规则转译：把"不需要理解业务"的 C# 方法体直接翻成 Java，不调模型。
    /// 覆盖赋值、判空、字符串处理、日志、数值解析、简单分支、foreach、switch、
    /// List/Dictionary 常用操作、常见 LINQ 链、?. 与 ??。
    /// 拿不准（异步、yield、DataTable、界面控件、复杂 lambda）就降级交回模型，
    /// 宁可漏转也不生成编译不过的代码。
    /// </summary>
    public static class CSharpToJava
    {
        /// <summary>遇到这些写法直接放弃（交给模型），不做半吊子转换。</summary>
        private static readonly string[] HardBlockers =
        {
            @"\basync\b", @"\bawait\b", @"\byield\b",
            @"\busing\s*\(",
            @"\bDataTable\b", @"\bDataRow\b", @"\bSqlCommand\b", @"\bSqlConnection\b", @"\bSqlDataReader\b",
            @"\bHttpClient\b", @"\bConfigurationManager\b", @"\bRegistry\b",
            @"\bFile\.", @"\bDirectory\.", @"\bPath\.",
            @"\bMath\.Round\(", @"\bMath\.Floor\(", @"\bMath\.Ceiling\(",
            @"\bout\s+\w+", @"\bref\s+\w+",
            @"\bnameof\(",
            @"\.ToString\(\)",
            @"\bdecimal\b",
            @"\bgoto\s+case\b", @"\?\?=",
            // MVC / Razor 里的视图概念在 Java 侧没有对应物，硬转必然编译不过
            @"\bViewBag\.", @"\bViewData\[", @"\bTempData\.", @"\bModelState\b", @"\bHttpContext\b",
            @"\bView\s*\(", @"\bPartialView\s*\(", @"\bRedirectToAction\s*\(", @"\bRedirect\s*\(",
            @"\bRequest\.", @"\bResponse\.", @"\bSession\[", @"\bUser\.Identity\b",
            @"\.OrderBy\(", @"\.OrderByDescending\(", @"\.GroupBy\(", @"\.Join\(", @"\.ForEach\(",
            // 界面 / 页面事件：控件和字段都在方法外面，落成服务端方法必然编译不过
            @"\bMessageBox\.", @"\bthis\.",
            @"\.Text\b", @"\.Checked\b", @"\.Items\.", @"\.SelectedIndex\b", @"\.Visible\b",
            @"\b(Txt|Btn|Lbl|Chk|Rad|Cmb|Dgv|Lsv|Pnl|Grp|Pic|Tsm|Mnu|Tab)\w*",
            @"\b_\w+\s*[\.=]"
        };

        /// <summary>转换完还残留这些，说明有漏网的 C# 语法，降级。</summary>
        private static readonly string[] Residuals =
        {
            @"\bvar\b", @"\bstring\b", @"\bbool\b", @"\bdecimal\b",
            @"\bConvert\.", @"\bDateTime\b", @"\bConsole\.", @"\bstring\.",
            @"\.Length\b", @"=>", @"\?\?", @"\?\.",
            @"\.ToUpper\(", @"\.ToLower\(", @"\.Substring\(", @"\.StartsWith\(", @"\.EndsWith\(",
            @"\.Trim\(", @"\.TrimEnd\(", @"\.TrimStart\(", @"\.Contains\(", @"\.Split\(",
            @"\.Parse\(", @"\.ToString\(", @"\.Equals\(", @"\bforeach\b",
            @"\bDictionary<", @"\bIList<", @"\bIEnumerable<", @"\bKeyValuePair<",
            @"\.Where\(", @"\.Select\(", @"\.ToList\(", @"\.Any\(", @"\.All\(", @"\.Add\(",
            @"\bMessageBox\."
        };

        private class VarInfo
        {
            /// <summary>string / array / list / dict / set / other</summary>
            public string Kind;
            public string Elem = "Object";
            public string Key = "Object";
            public string Value = "Object";
            public string JavaType = "Object";
        }

        /// <summary>
        /// 转一个方法体。dtoGetters 是"DTO 字段名 → getter 名"，把 req.UserName 改成 req.getUserName()；
        /// varTypes 是签名参数的类型（String / String[] / List&lt;Integer&gt; / Map&lt;String,Integer&gt;），
        /// 用来判断 .Length 变 .length() 还是 .length，以及 foreach 的元素类型。
        /// </summary>
        public static TranspileResult Convert(string body, string dtoParam, IDictionary<string, string> dtoGetters,
            IDictionary<string, string> varTypes = null)
        {
            var result = new TranspileResult { Confident = false };
            if (string.IsNullOrWhiteSpace(body)) return result;

            string code = StripComments(body);
            if (string.IsNullOrWhiteSpace(code)) return result;

            code = StripOuterBraces(code);

            // 结构级改写先做：它们会把 foreach / LINQ / 集合声明变成 Java 形状
            code = RewriteNullConditional(code);

            var vars = BuildVars(code, varTypes);
            code = RewriteStringEquals(code, vars);
            code = RewriteDictionaryIndexer(code, vars);
            code = RewriteForeach(code, vars);
            code = RewriteLinq(code, vars);
            code = RewriteCollections(code, vars);
            code = RewriteVarDecls(code, vars);

            foreach (string blocker in HardBlockers)
            {
                if (Regex.IsMatch(code, blocker))
                {
                    result.Issues.Add("命中不可自动转换的写法：" + blocker);
                    return result;
                }
            }

            if (!BracesBalanced(code))
            {
                result.Issues.Add("花括号不配对");
                return result;
            }

            // string / 数组的 .Length 是确定的：先按签名参数，再按方法内局部变量
            code = ReplaceLength(code, varTypes);
            code = ReplaceLength(code, CollectLocalTypesInCSharp(code));

            code = ReplaceStringsInterpolation(code);
            code = ApplyRewrites(code, dtoParam, dtoGetters);
            code = ReplaceLength(code, CollectLocalTypes(code));
            code = Reindent(code);

            if (string.IsNullOrWhiteSpace(code))
            {
                result.Issues.Add("转换后为空");
                return result;
            }

            foreach (string residual in Residuals)
            {
                if (Regex.IsMatch(code, residual))
                {
                    result.Issues.Add("残留 C# 语法：" + residual);
                    return result;
                }
            }

            result.Code = code.Trim();
            result.Confident = true;
            return result;
        }

        // ---------------- 变量类型表 ----------------

        /// <summary>把 Java 类型字符串拆成"容器 + 元素类型"，不认识就返回 null。</summary>
        private static VarInfo ParseJavaType(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return null;
            string t = type.Trim();

            if (t.EndsWith("[]", StringComparison.Ordinal))
                return new VarInfo { Kind = "array", Elem = t.Substring(0, t.Length - 2), JavaType = t };

            Match m = Regex.Match(t, @"^(?:java\.util\.)?List<(?<e>[^<>]+)>$");
            if (m.Success)
                return new VarInfo { Kind = "list", Elem = m.Groups["e"].Value.Trim(), JavaType = t };

            m = Regex.Match(t, @"^(?:java\.util\.)?Map<(?<k>[^<>]+),\s*(?<v>[^<>]+)>$");
            if (m.Success)
                return new VarInfo
                {
                    Kind = "dict",
                    Key = m.Groups["k"].Value.Trim(),
                    Value = m.Groups["v"].Value.Trim(),
                    JavaType = t
                };

            m = Regex.Match(t, @"^(?:java\.util\.)?Set<(?<e>[^<>]+)>$");
            if (m.Success)
                return new VarInfo { Kind = "set", Elem = m.Groups["e"].Value.Trim(), JavaType = t };

            if (t == "String") return new VarInfo { Kind = "string", Elem = "String", JavaType = "String" };
            return new VarInfo { Kind = "other", JavaType = t };
        }

        /// <summary>签名参数 + 方法内声明的集合/字符串变量，合成类型表。</summary>
        private static Dictionary<string, VarInfo> BuildVars(string code, IDictionary<string, string> varTypes)
        {
            var map = new Dictionary<string, VarInfo>(StringComparer.Ordinal);

            if (varTypes != null)
            {
                foreach (var kv in varTypes)
                {
                    VarInfo vi = ParseJavaType(kv.Value);
                    if (vi != null) map[kv.Key] = vi;
                }
            }

            // List<string> tags / Dictionary<string,int> map / HashSet<int> ids
            foreach (Match m in Regex.Matches(code,
                @"\b(?<t>(?:List<[^<>]+>|Dictionary<[^<>]+>|HashSet<[^<>]+>))\s+(?<n>\w+)\s*(?=[=;),])"))
            {
                VarInfo vi = ParseCsContainer(m.Groups["t"].Value);
                if (vi != null) map[m.Groups["n"].Value] = vi;
            }

            // string[] parts / int[] nums
            foreach (Match m in Regex.Matches(code,
                @"\b(?<t>string|int|long|double|bool|decimal|object)\s*\[\s*\]\s+(?<n>\w+)\s*(?=[=;),])"))
            {
                map[m.Groups["n"].Value] = new VarInfo
                {
                    Kind = "array",
                    Elem = MapType(m.Groups["t"].Value, boxed: true),
                    JavaType = MapType(m.Groups["t"].Value, boxed: true) + "[]"
                };
            }

            // var tags = new List<string>()
            foreach (Match m in Regex.Matches(code,
                @"\bvar\s+(?<n>\w+)\s*=\s*new\s+(?<t>(?:List<[^<>]+>|Dictionary<[^<>]+>|HashSet<[^<>]+>))\s*\("))
            {
                VarInfo vi = ParseCsContainer(m.Groups["t"].Value);
                if (vi != null) map[m.Groups["n"].Value] = vi;
            }

            return map;
        }

        private static VarInfo ParseCsContainer(string csType)
        {
            Match m = Regex.Match(csType, @"^List<(?<e>[^<>]+)>$");
            if (m.Success)
            {
                string e = MapType(m.Groups["e"].Value, boxed: true);
                return new VarInfo { Kind = "list", Elem = e, JavaType = "List<" + e + ">" };
            }

            m = Regex.Match(csType, @"^HashSet<(?<e>[^<>]+)>$");
            if (m.Success)
            {
                string e = MapType(m.Groups["e"].Value, boxed: true);
                return new VarInfo { Kind = "set", Elem = e, JavaType = "Set<" + e + ">" };
            }

            m = Regex.Match(csType, @"^Dictionary<(?<k>[^<>]+),\s*(?<v>[^<>]+)>$");
            if (m.Success)
            {
                string k = MapType(m.Groups["k"].Value, boxed: true);
                string v = MapType(m.Groups["v"].Value, boxed: true);
                return new VarInfo { Kind = "dict", Key = k, Value = v, JavaType = "Map<" + k + ", " + v + ">" };
            }

            return null;
        }

        /// <summary>C# 简单类型 → Java。boxed 表示泛型位置（int 要变 Integer）。</summary>
        private static string MapType(string csType, bool boxed)
        {
            string t = (csType ?? string.Empty).Trim();
            switch (t)
            {
                case "string": return "String";
                case "int": return boxed ? "Integer" : "int";
                case "long": return boxed ? "Long" : "long";
                case "double": return boxed ? "Double" : "double";
                case "float": return boxed ? "Float" : "float";
                case "bool": return boxed ? "Boolean" : "boolean";
                case "decimal": return "BigDecimal";
                case "object": return "Object";
                case "DateTime": return "LocalDateTime";
                case "Guid": return "String";
                default: return t;
            }
        }

        // ---------------- 结构级改写 ----------------

        /// <summary>C# 的字符串 == 是值比较，Java 是引用比较，必须改成 equals。</summary>
        private static string RewriteStringEquals(string code, Dictionary<string, VarInfo> vars)
        {
            foreach (var kv in vars)
            {
                if (kv.Value.Kind != "string") continue;
                string name = Regex.Escape(kv.Key);
                code = Regex.Replace(code, @"\b" + name + @"\s*!=\s*""(?<s>[^""]*)""",
                    m => "!\"" + m.Groups["s"].Value + "\".equals(" + kv.Key + ")");
                code = Regex.Replace(code, @"\b" + name + @"\s*==\s*""(?<s>[^""]*)""",
                    m => "\"" + m.Groups["s"].Value + "\".equals(" + kv.Key + ")");
            }

            // 两个已知字符串变量之间比较，用 Objects.equals 才不会空指针
            var strings = vars.Where(v => v.Value.Kind == "string").Select(v => v.Key).ToList();
            foreach (string a in strings)
            {
                foreach (string b in strings)
                {
                    if (a == b) continue;
                    code = Regex.Replace(code, @"\b" + Regex.Escape(a) + @"\s*==\s*" + Regex.Escape(b) + @"\b",
                        "java.util.Objects.equals(" + a + ", " + b + ")");
                    code = Regex.Replace(code, @"\b" + Regex.Escape(a) + @"\s*!=\s*" + Regex.Escape(b) + @"\b",
                        "!java.util.Objects.equals(" + a + ", " + b + ")");
                }
            }

            return code;
        }

        /// <summary>a?.Name → (a == null ? null : a.Name)；a ?? b → (a != null ? a : b)。</summary>
        private static string RewriteNullConditional(string code)
        {
            code = Regex.Replace(code, @"(?<r>\b\w+(?:\.\w+)*)\?\.(?<m>\w+)",
                m => "(" + m.Groups["r"].Value + " == null ? null : " + m.Groups["r"].Value + "." + m.Groups["m"].Value + ")");

            code = Regex.Replace(code, @"(?<a>\([^()]*\)|\b\w+(?:\.\w+\(\))?)\s*\?\?\s*(?<b>[^;,)\r\n]+)",
                m => "(" + m.Groups["a"].Value + " != null ? " + m.Groups["a"].Value + " : " + m.Groups["b"].Value.Trim() + ")");

            return code;
        }

        /// <summary>map[key] = v; → map.put(key, v);   map[key] → map.get(key)</summary>
        private static string RewriteDictionaryIndexer(string code, Dictionary<string, VarInfo> vars)
        {
            foreach (var kv in vars.Where(v => v.Value.Kind == "dict").ToList())
            {
                string name = Regex.Escape(kv.Key);
                code = Regex.Replace(code, @"\b" + name + @"\s*\[(?<k>[^\[\]]+)\]\s*=(?!=)\s*(?<v>[^;]+);",
                    m => kv.Key + ".put(" + m.Groups["k"].Value.Trim() + ", " + m.Groups["v"].Value.Trim() + ");");

                code = Regex.Replace(code, @"\b" + name + @"\s*\[(?<k>[^\[\]]+)\]",
                    m => kv.Key + ".get(" + m.Groups["k"].Value.Trim() + ")");
            }
            return code;
        }

        /// <summary>foreach (var x in list) → for (String x : list)，字典按 entrySet 走。</summary>
        private static string RewriteForeach(string code, Dictionary<string, VarInfo> vars)
        {
            var failures = new List<string>();

            string rewritten = Regex.Replace(code,
                @"foreach\s*\(\s*(?<decl>[^()]+?)\s+in\s+(?<expr>[^()]+(?:\([^()]*\))?[^()]*)\)",
                m =>
                {
                    string decl = m.Groups["decl"].Value.Trim();
                    string expr = m.Groups["expr"].Value.Trim();
                    string[] parts = decl.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 2)
                    {
                        failures.Add("foreach 声明无法识别：" + decl);
                        return m.Value;
                    }

                    string typeToken = parts[0];
                    string varName = parts[1];

                    VarInfo source = ResolveSource(expr, vars);
                    if (source == null)
                    {
                        failures.Add("foreach 的集合类型未知：" + expr);
                        return m.Value;
                    }

                    if (source.Kind == "dict")
                    {
                        bool isKvPair = typeToken == "var" || typeToken == "KeyValuePair"
                                        || typeToken.StartsWith("KeyValuePair<", StringComparison.Ordinal);
                        if (!isKvPair)
                        {
                            failures.Add("foreach 遍历字典但元素不是键值对：" + decl);
                            return m.Value;
                        }
                        return "for (java.util.Map.Entry<" + source.Key + ", " + source.Value + "> "
                               + varName + " : " + expr + ".entrySet())";
                    }

                    string elemType = source.Kind == "array" || source.Kind == "list" || source.Kind == "set"
                        ? source.Elem
                        : typeToken == "var" ? "Object" : MapType(typeToken, boxed: true);

                    if (typeToken != "var" && source.Kind == "other")
                    {
                        failures.Add("foreach 的集合类型未知：" + expr);
                        return m.Value;
                    }

                    return "for (" + elemType + " " + varName + " : " + expr + ")";
                });

            if (failures.Count > 0) return code;   // 不自信就整个方法交回模型，别半改
            return rewritten;
        }

        /// <summary>推导 foreach 遍历的表达式是什么类型。</summary>
        private static VarInfo ResolveSource(string expr, Dictionary<string, VarInfo> vars)
        {
            string e = expr.Trim();

            if (Regex.IsMatch(e, @"^\w+$") && vars.ContainsKey(e)) return vars[e];

            // xxx.Split(...) 结果一定是 String[]
            if (e.IndexOf(".Split(", StringComparison.Ordinal) >= 0
                || e.IndexOf(".split(", StringComparison.Ordinal) >= 0)
                return new VarInfo { Kind = "array", Elem = "String", JavaType = "String[]" };

            return null;
        }

        /// <summary>常见 LINQ 链 → Stream。只做能保证语义等价的几种。</summary>
        private static string RewriteLinq(string code, Dictionary<string, VarInfo> vars)
        {
            const string Collect = ".collect(java.util.stream.Collectors.toList())";

            // Where + Select + ToList
            code = Regex.Replace(code,
                @"(?<recv>[\w\.]+(?:\([^()]*\))?)\.Where\((?<p>\w+)\s*=>\s*(?<c>[^()]*(?:\([^()]*\))?[^()]*)\)\.Select\((?<p2>\w+)\s*=>\s*(?<s>[^()]*(?:\([^()]*\))?[^()]*)\)\.ToList\(\)",
                m => StreamOf(m.Groups["recv"].Value, vars) + ".filter(" + m.Groups["p"].Value + " -> "
                     + FixLambdaBody(m.Groups["p"].Value, m.Groups["c"].Value, m.Groups["recv"].Value, vars) + ").map("
                     + m.Groups["p2"].Value + " -> "
                     + FixLambdaBody(m.Groups["p2"].Value, m.Groups["s"].Value, m.Groups["recv"].Value, vars)
                     + ")" + Collect);

            // Where + ToList
            code = Regex.Replace(code,
                @"(?<recv>[\w\.]+(?:\([^()]*\))?)\.Where\((?<p>\w+)\s*=>\s*(?<c>[^()]*(?:\([^()]*\))?[^()]*)\)\.ToList\(\)",
                m => StreamOf(m.Groups["recv"].Value, vars) + ".filter(" + m.Groups["p"].Value + " -> "
                     + FixLambdaBody(m.Groups["p"].Value, m.Groups["c"].Value, m.Groups["recv"].Value, vars) + ")" + Collect);

            // Select + ToList
            code = Regex.Replace(code,
                @"(?<recv>[\w\.]+(?:\([^()]*\))?)\.Select\((?<p>\w+)\s*=>\s*(?<s>[^()]*(?:\([^()]*\))?[^()]*)\)\.ToList\(\)",
                m => StreamOf(m.Groups["recv"].Value, vars) + ".map(" + m.Groups["p"].Value + " -> "
                     + FixLambdaBody(m.Groups["p"].Value, m.Groups["s"].Value, m.Groups["recv"].Value, vars) + ")" + Collect);

            // Where + Any / Any(predicate)
            code = Regex.Replace(code,
                @"(?<recv>[\w\.]+(?:\([^()]*\))?)\.Where\((?<p>\w+)\s*=>\s*(?<c>[^()]*(?:\([^()]*\))?[^()]*)\)\.Any\(\)",
                m => StreamOf(m.Groups["recv"].Value, vars) + ".anyMatch(" + m.Groups["p"].Value + " -> "
                     + FixLambdaBody(m.Groups["p"].Value, m.Groups["c"].Value, m.Groups["recv"].Value, vars) + ")");

            code = Regex.Replace(code,
                @"(?<recv>[\w\.]+(?:\([^()]*\))?)\.Any\((?<p>\w+)\s*=>\s*(?<c>[^()]*(?:\([^()]*\))?[^()]*)\)",
                m => StreamOf(m.Groups["recv"].Value, vars) + ".anyMatch(" + m.Groups["p"].Value + " -> "
                     + FixLambdaBody(m.Groups["p"].Value, m.Groups["c"].Value, m.Groups["recv"].Value, vars) + ")");

            code = Regex.Replace(code,
                @"(?<recv>[\w\.]+(?:\([^()]*\))?)\.All\((?<p>\w+)\s*=>\s*(?<c>[^()]*(?:\([^()]*\))?[^()]*)\)",
                m => StreamOf(m.Groups["recv"].Value, vars) + ".allMatch(" + m.Groups["p"].Value + " -> "
                     + FixLambdaBody(m.Groups["p"].Value, m.Groups["c"].Value, m.Groups["recv"].Value, vars) + ")");

            return code;
        }

        /// <summary>数组要 java.util.Arrays.stream(...)，集合直接 .stream()。</summary>
        private static string StreamOf(string recv, Dictionary<string, VarInfo> vars)
        {
            VarInfo src = ResolveSource(recv, vars);
            if (src != null && src.Kind == "array")
                return "java.util.Arrays.stream(" + recv + ")";
            return recv + ".stream()";
        }

        /// <summary>lambda 体里的 .Length / .Trim 之类要按元素类型先改掉。</summary>
        private static string FixLambdaBody(string param, string body, string recv, Dictionary<string, VarInfo> vars)
        {
            VarInfo src = ResolveSource(recv, vars);
            string elem = src != null ? src.Elem : "String";

            string b = body.Trim();
            if (elem == "String")
                b = Regex.Replace(b, @"\b" + Regex.Escape(param) + @"\.Length\b", param + ".length()");
            return b;
        }

        /// <summary>List/Dictionary 的声明和常用方法改成 Java 版本（按变量名精确改，不乱替换）。</summary>
        private static string RewriteCollections(string code, Dictionary<string, VarInfo> vars)
        {
            // 声明：List<string> tags = new List<string>();
            code = Regex.Replace(code,
                @"\bList<(?<e>[^<>]+)>(?=\s+\w)",
                m => "List<" + MapType(m.Groups["e"].Value, boxed: true) + ">");
            code = Regex.Replace(code,
                @"\bDictionary<(?<k>[^<>]+),\s*(?<v>[^<>]+)>(?=\s+\w)",
                m => "Map<" + MapType(m.Groups["k"].Value, boxed: true) + ", "
                     + MapType(m.Groups["v"].Value, boxed: true) + ">");
            code = Regex.Replace(code,
                @"\bHashSet<(?<e>[^<>]+)>(?=\s+\w)",
                m => "java.util.Set<" + MapType(m.Groups["e"].Value, boxed: true) + ">");

            // new List<string>() → new java.util.ArrayList<>()
            code = Regex.Replace(code, @"new\s+List<[^<>]+>\s*\(", "new java.util.ArrayList<>(");
            code = Regex.Replace(code, @"new\s+Dictionary<[^<>]+>\s*\(", "new java.util.HashMap<>(");
            code = Regex.Replace(code, @"new\s+HashSet<[^<>]+>\s*\(", "new java.util.HashSet<>(");

            foreach (var kv in vars)
            {
                string name = Regex.Escape(kv.Key);
                VarInfo vi = kv.Value;
                if (vi.Kind == "list")
                {
                    code = Regex.Replace(code, @"\b" + name + @"\.AddRange\s*\(", kv.Key + ".addAll(");
                    code = Regex.Replace(code, @"\b" + name + @"\.Add\s*\(", kv.Key + ".add(");
                    code = Regex.Replace(code, @"\b" + name + @"\.RemoveAt\s*\(", kv.Key + ".remove(");
                    code = Regex.Replace(code, @"\b" + name + @"\.ElementAt\s*\(", kv.Key + ".get(");
                    code = Regex.Replace(code, @"\b" + name + @"\.Insert\s*\(", kv.Key + ".add(");
                    code = Regex.Replace(code, @"\b" + name + @"\.Contains\s*\(", kv.Key + ".contains(");
                    code = Regex.Replace(code, @"\b" + name + @"\.Clear\s*\(\s*\)", kv.Key + ".clear()");
                    code = Regex.Replace(code, @"\b" + name + @"\.Count\b", kv.Key + ".size()");
                }
                else if (vi.Kind == "dict")
                {
                    code = Regex.Replace(code, @"\b" + name + @"\.ContainsKey\s*\(", kv.Key + ".containsKey(");
                    code = Regex.Replace(code, @"\b" + name + @"\.ContainsValue\s*\(", kv.Key + ".containsValue(");
                    code = Regex.Replace(code, @"\b" + name + @"\.Keys\b", kv.Key + ".keySet()");
                    code = Regex.Replace(code, @"\b" + name + @"\.Values\b", kv.Key + ".values()");
                    code = Regex.Replace(code, @"\b" + name + @"\.Count\b", kv.Key + ".size()");
                }
                else if (vi.Kind == "set")
                {
                    code = Regex.Replace(code, @"\b" + name + @"\.Add\s*\(", kv.Key + ".add(");
                    code = Regex.Replace(code, @"\b" + name + @"\.Contains\s*\(", kv.Key + ".contains(");
                    code = Regex.Replace(code, @"\b" + name + @"\.Count\b", kv.Key + ".size()");
                }
            }

            return code;
        }

        /// <summary>var x = "a"; / var x = 1; / var x = new Foo(); 这类能定类型的，补回显式类型。</summary>
        private static string RewriteVarDecls(string code, Dictionary<string, VarInfo> vars)
        {
            return Regex.Replace(code, @"\bvar\s+(?<n>\w+)\s*=\s*(?<r>[^;]+);", m =>
            {
                string name = m.Groups["n"].Value;
                string rhs = m.Groups["r"].Value.Trim();

                // var result = new List<string>() 已经被改写成 new java.util.ArrayList<>()，
                // 类型只能从变量表里拿
                VarInfo known;
                if (vars.TryGetValue(name, out known) && known.Kind != "other")
                    return known.JavaType + " " + name + " = " + rhs + ";";

                string type = InferType(rhs, vars);
                if (type == null) return m.Value;

                return type + " " + name + " = " + rhs + ";";
            });
        }

        private static string InferType(string rhs, Dictionary<string, VarInfo> vars)
        {
            if (rhs.StartsWith("\"", StringComparison.Ordinal)) return "String";
            if (rhs == "true" || rhs == "false") return "boolean";
            if (Regex.IsMatch(rhs, @"^-?\d+$")) return "int";
            if (Regex.IsMatch(rhs, @"^-?\d+\.\d+$")) return "double";

            Match m = Regex.Match(rhs, @"^new\s+(?<t>List<[^<>]+>|Dictionary<[^<>]+>|HashSet<[^<>]+>|[A-Z]\w*(?:<[^<>]+>)?)\s*\(");
            if (m.Success)
            {
                VarInfo c = ParseCsContainer(m.Groups["t"].Value);
                if (c != null) return c.JavaType;
                return m.Groups["t"].Value;
            }

            if (Regex.IsMatch(rhs, @"^\w+$"))
            {
                VarInfo v;
                if (vars.TryGetValue(rhs, out v) && v.Kind != "other") return v.JavaType;
            }

            return null;
        }

        // ---------------- 表达式级改写 ----------------

        private static string ReplaceLength(string code, IDictionary<string, string> types)
        {
            if (types == null) return code;

            foreach (var kv in types)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value)) continue;
                string suffix = kv.Value.EndsWith("[]", StringComparison.Ordinal) ? ".length" : ".length()";
                code = Regex.Replace(code, @"\b" + Regex.Escape(kv.Key) + @"\.Length\b", kv.Key + suffix);
            }
            return code;
        }

        /// <summary>C# 侧的局部声明（string value、string[] parts），在类型替换前就能认出字符串。</summary>
        private static Dictionary<string, string> CollectLocalTypesInCSharp(string code)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(code, @"\b(?<type>string|string\[\]|int\[\])\s+(?<name>\w+)\s*[=;]"))
                map[m.Groups["name"].Value] = m.Groups["type"].Value.EndsWith("[]", StringComparison.Ordinal)
                    ? "String[]"
                    : "String";
            return map;
        }

        /// <summary>Java 侧的局部声明（String value = ...），类型替换之后补一轮。</summary>
        private static Dictionary<string, string> CollectLocalTypes(string code)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(code, @"\b(?<type>String|String\[\]|int\[\]|Integer\[\])\s+(?<name>\w+)\s*[=;]"))
                map[m.Groups["name"].Value] = m.Groups["type"].Value;
            return map;
        }

        private static string ApplyRewrites(string code, string dtoParam, IDictionary<string, string> dtoGetters)
        {
            // ---- 类型 ----
            code = Regex.Replace(code, @"\bstring\[\]", "String[]");
            code = Regex.Replace(code, @"\bint\[\]", "int[]");
            code = Regex.Replace(code, @"\bstring(?=\s+\w)", "String");
            code = Regex.Replace(code, @"\bbool(?=\s+\w)", "boolean");
            code = Regex.Replace(code, @"\bdecimal(?=\s+\w)", "BigDecimal");
            code = Regex.Replace(code, @"\bobject(?=\s+\w)", "Object");
            code = Regex.Replace(code, @"\bDateTime(?=\s+\w)", "LocalDateTime");

            // ---- 数值 / 布尔解析 ----
            code = code.Replace("int.Parse(", "Integer.parseInt(")
                       .Replace("long.Parse(", "Long.parseLong(")
                       .Replace("double.Parse(", "Double.parseDouble(")
                       .Replace("decimal.Parse(", "new BigDecimal(")
                       .Replace("Convert.ToInt32(", "Integer.parseInt(")
                       .Replace("Convert.ToInt64(", "Long.parseLong(")
                       .Replace("Convert.ToDecimal(", "new BigDecimal(")
                       .Replace("Convert.ToDouble(", "Double.parseDouble(")
                       .Replace("Convert.ToString(", "String.valueOf(")
                       .Replace("Convert.ToBoolean(", "Boolean.parseBoolean(");

            // ---- 控制台 ----
            code = code.Replace("Console.WriteLine(", "System.out.println(")
                       .Replace("Console.Write(", "System.out.print(")
                       .Replace("Console.ReadLine()", "new java.util.Scanner(System.in).nextLine()");

            // ---- 异常 ----
            code = Regex.Replace(code, @"new\s+Exception\(", "new RuntimeException(");
            code = Regex.Replace(code, @"new\s+ArgumentException\(", "new IllegalArgumentException(");
            code = Regex.Replace(code, @"new\s+InvalidOperationException\(", "new IllegalStateException(");
            code = Regex.Replace(code, @"new\s+NotImplementedException\(", "new UnsupportedOperationException(");

            // ---- 字符串静态方法 ----
            code = Regex.Replace(code, @"string\.IsNullOrEmpty\((?<a>[^()]*(?:\([^()]*\))?[^()]*)\)",
                "(${a} == null || (${a}).isEmpty())");
            code = Regex.Replace(code, @"string\.IsNullOrWhiteSpace\((?<a>[^()]*(?:\([^()]*\))?[^()]*)\)",
                "(${a} == null || (${a}).trim().isEmpty())");
            code = code.Replace("string.Format(", "String.format(");

            // ---- 字符串实例方法（顺序敏感：先长后短）----
            code = code.Replace(".ToUpperInvariant()", ".toUpperCase()")
                       .Replace(".ToLowerInvariant()", ".toLowerCase()")
                       .Replace(".ToUpper()", ".toUpperCase()")
                       .Replace(".ToLower()", ".toLowerCase()")
                       .Replace(".TrimEnd()", ".trim()")
                       .Replace(".TrimStart()", ".trim()")
                       .Replace(".Trim()", ".trim()")
                       .Replace(".StartsWith(", ".startsWith(")
                       .Replace(".EndsWith(", ".endsWith(")
                       .Replace(".Substring(", ".substring(")
                       .Replace(".IndexOf(", ".indexOf(")
                       .Replace(".Contains(", ".contains(")
                       .Replace(".Replace(", ".replace(")
                       .Replace(".Equals(", ".equals(");

            // Split 的字符串参数在 Java 里是正则，必须 quote
            code = Regex.Replace(code, @"\.Split\((?<a>'[^']*'|[^()]*)\)",
                m => ".split(java.util.regex.Pattern.quote(" + CharToStr(m.Groups["a"].Value.Trim()) + "))");

            // ---- 日期 ----
            code = code.Replace("DateTime.Now", "LocalDateTime.now()")
                       .Replace("DateTime.Today", "LocalDate.now()")
                       .Replace("DateTime.UtcNow", "LocalDateTime.now(java.time.ZoneOffset.UTC)");

            // ---- DTO 属性 → getter ----
            if (!string.IsNullOrWhiteSpace(dtoParam) && dtoGetters != null && dtoGetters.Count > 0)
            {
                code = Regex.Replace(code, @"\b" + Regex.Escape(dtoParam) + @"\.(?<f>\w+)\b(?!\s*\()",
                    m =>
                    {
                        string field = m.Groups["f"].Value;
                        string getter;
                        return dtoGetters.TryGetValue(field, out getter)
                            ? dtoParam + "." + getter + "()"
                            : m.Value;
                    });
            }

            return code;
        }

        private static string CharToStr(string token)
        {
            if (token.Length >= 3 && token.StartsWith("'") && token.EndsWith("'"))
                return "\"" + token.Substring(1, token.Length - 2) + "\"";
            return token;
        }

        /// <summary>$"共 {count} 条" → String.format("共 %s 条", count)</summary>
        private static string ReplaceStringsInterpolation(string code)
        {
            return Regex.Replace(code, @"\$""(?<t>[^""]*)""", m =>
            {
                string template = m.Groups["t"].Value;
                var args = new List<string>();
                string format = Regex.Replace(template, @"\{(?<e>[^{}]+)\}", mm =>
                {
                    args.Add(mm.Groups["e"].Value.Trim());
                    return "%s";
                });
                return args.Count == 0
                    ? "\"" + format + "\""
                    : "String.format(\"" + format + "\", " + string.Join(", ", args) + ")";
            });
        }

        /// <summary>方法体外面那层 { } 是语句块，去掉，否则生成出来会多一层大括号。</summary>
        private static string StripOuterBraces(string code)
        {
            string t = code.Trim();
            if (!t.StartsWith("{", StringComparison.Ordinal) || !t.EndsWith("}", StringComparison.Ordinal))
                return code;

            int depth = 0;
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i] == '{') depth++;
                else if (t[i] == '}')
                {
                    depth--;
                    if (depth == 0) return i == t.Length - 1 ? t.Substring(1, t.Length - 2) : code;
                }
            }
            return code;
        }

        private static string StripComments(string code)
        {
            code = Regex.Replace(code, @"/\*[\s\S]*?\*/", string.Empty);
            code = Regex.Replace(code, @"(?m)^\s*//.*$", string.Empty);
            return code;
        }

        private static bool BracesBalanced(string code)
        {
            int depth = 0;
            foreach (char c in code)
            {
                if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth < 0) return false;
                }
            }
            return depth == 0;
        }

        /// <summary>按大括号层级重新缩进，生成出来的代码才像人写的。</summary>
        private static string Reindent(string code)
        {
            var lines = code.Replace("\r", string.Empty).Split('\n');
            var sb = new StringBuilder();
            int depth = 0;
            bool caseBody = false;

            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;

                // 单独的 "{" 挂到上一行末尾，输出才像 Java 而不是 C# 风格
                if (line == "{" && sb.Length > 0)
                {
                    while (sb.Length > 0 && (sb[sb.Length - 1] == '\n' || sb[sb.Length - 1] == '\r'))
                        sb.Length--;
                    sb.AppendLine(" {");
                    depth++;
                    continue;
                }

                // switch 的 case 体算一层，遇到下一个 case / default / 收尾括号先退回去
                if (caseBody && (line.StartsWith("case ", StringComparison.Ordinal)
                                 || line.StartsWith("default:", StringComparison.Ordinal)
                                 || line.StartsWith("}", StringComparison.Ordinal)))
                {
                    if (depth > 0) depth--;
                    caseBody = false;
                }

                bool startsClose = line.StartsWith("}", StringComparison.Ordinal);
                if (startsClose && depth > 0) depth--;

                sb.Append(' ', depth * 4).AppendLine(line);

                int opens = line.Count(c => c == '{');
                int closes = line.Count(c => c == '}');
                depth += opens - closes;
                if (startsClose) depth++;
                if (depth < 0) depth = 0;

                if (Regex.IsMatch(line, @"^(case\b.*|default)\s*:$"))
                {
                    depth++;
                    caseBody = true;
                }
            }

            return sb.ToString().TrimEnd();
        }
    }
}