using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CsConvert.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CsConvert.Analysis
{
    /// <summary>
    /// WinForms 适配器：解析 *.Designer.cs 的 InitializeComponent，得到控件树和事件绑定，
    /// 再从 code-behind 里取出事件方法体，产出页面规格。
    /// </summary>
    public class WinFormsAnalyzer
    {
        private static readonly HashSet<string> ComponentBlacklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Container", "IContainer", "ErrorProvider", "ToolTip", "HelpProvider",
            "ImageList", "Timer", "BackgroundWorker", "BindingSource", "ToolStripMenuItem"
        };

        public void Analyze(ProjectIr ir, List<string> files)
        {
            CodeIndex index = CodeIndex.Build(files);

            var designers = files.Where(f => f.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)).ToList();
            if (designers.Count == 0)
            {
                // 没有独立 designer 的工程：退化为"按 InitializeComponent 存在与否"找
                designers = files.Where(f => File.ReadAllText(f).Contains("InitializeComponent")).ToList();
            }

            foreach (string file in designers)
            {
                PageSpec page = ParseDesigner(file);
                if (page == null) continue;

                // 事件方法体从 code-behind 取
                foreach (ActionSpec action in page.Actions)
                {
                    IndexedMethod method = index.FindMethod(action.Name);
                    if (method != null)
                    {
                        action.Body = method.Body;
                        action.Signature = method.Signature;
                        action.ReturnType = method.ReturnType;
                        foreach (ParamSpecLite p in method.Params)
                            action.Params.Add(new ParamSpec(p.Type, p.Name));
                    }
                }

                page.Actions = page.Actions.Where(a => !string.IsNullOrWhiteSpace(a.Body)).ToList();
                ir.Pages.Add(page);
            }

            // 业务类（非 Form / 非 Designer）
            foreach (IndexedClass cls in index.Classes)
            {
                if (cls.Name.EndsWith("Form", StringComparison.OrdinalIgnoreCase)) continue;
                if (cls.FilePath.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)) continue;

                var service = new ServiceSpec { Class = cls.Name, Namespace = cls.Namespace };
                foreach (IndexedMethod m in cls.Methods)
                {
                    service.Methods.Add(new MethodSpec
                    {
                        Name = m.Name,
                        Signature = m.Signature,
                        ReturnType = m.ReturnType,
                        Body = m.Body,
                        Params = m.Params.Select(p => new ParamSpec(p.Type, p.Name)).ToList()
                    });
                }
                if (service.Methods.Count > 0) ir.Services.Add(service);

                if (cls.Properties.Count > 0 && cls.Name.EndsWith("Model", StringComparison.OrdinalIgnoreCase)
                    || cls.Properties.Count > 2 && !cls.Name.EndsWith("Form", StringComparison.OrdinalIgnoreCase))
                {
                    ir.Models.Add(new ModelSpec
                    {
                        Class = cls.Name,
                        Properties = cls.Properties.Select(p => new PropertySpec(p.Type, p.Name)).ToList()
                    });
                }
            }
        }

        private static PageSpec ParseDesigner(string file)
        {
            string text = File.ReadAllText(file);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
            MethodDeclarationSyntax init = tree.GetRoot()
                .DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.Text == "InitializeComponent");
            if (init == null || init.Body == null) return null;

            string body = init.Body.ToString();
            string pageName = Path.GetFileName(file).Replace(".Designer.cs", string.Empty);

            var page = new PageSpec
            {
                Name = pageName,
                Route = "/" + ToKebab(pageName.Replace("Form", string.Empty).Replace("Window", string.Empty)),
                SourceFile = file
            };

            var controls = new Dictionary<string, ControlNode>(StringComparer.OrdinalIgnoreCase);
            var parentOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 1) 控件创建
            MatchCollection creations = Regex.Matches(body,
                @"this\.(?<name>\w+)\s*=\s*new\s+(?:[\w\.]+\.)?(?<type>\w+)\s*\(\s*\)\s*;");
            foreach (Match m in creations)
            {
                string name = m.Groups["name"].Value;
                string type = m.Groups["type"].Value;
                if (ComponentBlacklist.Contains(type) || string.Equals(name, "components", StringComparison.OrdinalIgnoreCase)) continue;

                controls[name] = new ControlNode { Name = name, Type = type };
            }

            // 2) 属性赋值
            foreach (Match m in Regex.Matches(body, @"this\.(?<name>\w+)\.(?<prop>\w+)\s*=\s*(?<value>[^;]+);"))
            {
                string name = m.Groups["name"].Value;
                if (!controls.TryGetValue(name, out ControlNode node)) continue;

                string prop = m.Groups["prop"].Value;
                string value = m.Groups["value"].Value.Trim();

                if (string.Equals(prop, "Text", StringComparison.OrdinalIgnoreCase))
                {
                    node.Text = Unquote(value);
                }
                else if (string.Equals(prop, "Location", StringComparison.OrdinalIgnoreCase))
                {
                    Match pt = Regex.Match(value, @"\(\s*(?<x>-?\d+)\s*,\s*(?<y>-?\d+)\s*\)");
                    if (pt.Success)
                    {
                        node.X = int.Parse(pt.Groups["x"].Value);
                        node.Y = int.Parse(pt.Groups["y"].Value);
                    }
                }
                else if (string.Equals(prop, "Size", StringComparison.OrdinalIgnoreCase))
                {
                    Match sz = Regex.Match(value, @"\(\s*(?<w>\d+)\s*,\s*(?<h>\d+)\s*\)");
                    if (sz.Success)
                    {
                        node.Width = int.Parse(sz.Groups["w"].Value);
                        node.Height = int.Parse(sz.Groups["h"].Value);
                    }
                }
            }

            // 3) 容器关系 this.parent.Controls.Add(this.child)
            foreach (Match m in Regex.Matches(body,
                @"this\.(?<parent>\w+)\.Controls\.Add\(this\.(?<child>\w+)\);"))
            {
                string parent = m.Groups["parent"].Value;
                string child = m.Groups["child"].Value;
                if (string.Equals(parent, "this", StringComparison.OrdinalIgnoreCase)) continue;
                if (controls.ContainsKey(parent) && controls.ContainsKey(child)) parentOf[child] = parent;
            }

            // 4) 事件绑定
            foreach (Match m in Regex.Matches(body,
                @"this\.(?<ctrl>\w+)\.(?<evt>\w+)\s*\+=\s*(?:new\s+[\w\.]+\s*\(\s*)?(?:this\.)?(?<handler>\w+)\s*\)?\s*;"))
            {
                string ctrl = m.Groups["ctrl"].Value;
                if (!controls.TryGetValue(ctrl, out ControlNode node)) continue;

                string evt = m.Groups["evt"].Value;
                string handler = m.Groups["handler"].Value;

                node.EventName = evt;
                node.Handler = handler;
                page.Actions.Add(new ActionSpec
                {
                    Id = handler,
                    Name = handler,
                    Control = ctrl,
                    Event = evt,
                    HttpMethod = string.Equals(evt, "Load", StringComparison.OrdinalIgnoreCase) ? "GET" : "POST",
                    Route = "/api/" + pageName.ToLowerInvariant() + "/" + Naming.Kebab(Naming.ActionBase(handler, ctrl, evt))
                });
            }

            // 5) DataGridView 列定义 → 子节点，供前端生成表头
            foreach (Match m in Regex.Matches(body, @"this\.(?<g>\w+)\.Columns\.AddRange\((?<body>[^;]*)\);", RegexOptions.Singleline))
            {
                string gridName = m.Groups["g"].Value;
                if (!controls.TryGetValue(gridName, out ControlNode grid)) continue;

                foreach (Match col in Regex.Matches(m.Groups["body"].Value,
                    @"new\s+(?:[\w\.]+\.)?\w*Column\s*(?:\(\s*\))?\s*\{(?<attrs>[^}]*)\}"))
                {
                    string attrs = col.Groups["attrs"].Value;
                    string header = Regex.Match(attrs, @"HeaderText\s*=\s*""(?<v>[^""]*)""").Groups["v"].Value;
                    string name = Regex.Match(attrs, @"\bName\s*=\s*""(?<v>[^""]*)""").Groups["v"].Value;
                    string prop = Regex.Match(attrs, @"DataPropertyName\s*=\s*""(?<v>[^""]*)""").Groups["v"].Value;

                    // 只有真正带表头的元素才算一列（数组声明本身会被匹配到一次空壳）
                    if (string.IsNullOrWhiteSpace(header) && string.IsNullOrWhiteSpace(name)) continue;

                    grid.Children.Add(new ControlNode
                    {
                        Type = "GridColumn",
                        Name = !string.IsNullOrWhiteSpace(prop) ? prop : name,
                        Text = header
                    });
                }
            }

            // 6) 窗体标题
            Match title = Regex.Match(body, @"^\s*this\.Text\s*=\s*(?<v>[^;]+);", RegexOptions.Multiline);
            page.Title = title.Success ? Unquote(title.Groups["v"].Value.Trim()) : pageName;

            // 7) 组装容器树
            foreach (ControlNode node in controls.Values)
            {
                if (parentOf.TryGetValue(node.Name, out string parent) && controls.TryGetValue(parent, out ControlNode pnode))
                    pnode.Children.Add(node);
                else
                    page.Controls.Add(node);
            }

            return page;
        }

        private static string Unquote(string raw)
        {
            if (raw.StartsWith("\"", StringComparison.Ordinal) && raw.EndsWith("\"", StringComparison.Ordinal) && raw.Length >= 2)
                return raw.Substring(1, raw.Length - 2).Replace("\\\"", "\"").Replace("\\\\", "\\");
            return raw;
        }

        internal static string ToKebab(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsUpper(c))
                {
                    if (i > 0 && name[i - 1] != '_' && !char.IsUpper(name[i - 1])) sb.Append('-');
                    sb.Append(char.ToLowerInvariant(c));
                }
                else if (c == '_') sb.Append('-');
                else sb.Append(c);
            }
            return sb.ToString().Trim('-');
        }
    }
}