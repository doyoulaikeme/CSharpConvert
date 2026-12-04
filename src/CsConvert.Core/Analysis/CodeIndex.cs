using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CsConvert.Analysis
{
    public class IndexedMethod
    {
        public string Class { get; set; }
        public string Name { get; set; }
        public string Signature { get; set; }
        public string ReturnType { get; set; }
        public string Body { get; set; }
        public List<string> Attributes { get; set; } = new List<string>();
        public List<ParamSpecLite> Params { get; set; } = new List<ParamSpecLite>();
        public string FilePath { get; set; }
    }

    public class ParamSpecLite
    {
        public string Type { get; set; }
        public string Name { get; set; }
    }

    public class IndexedProperty
    {
        public string Type { get; set; }
        public string Name { get; set; }
    }

    public class IndexedClass
    {
        public string Name { get; set; }
        public string Namespace { get; set; }
        public List<string> BaseTypes { get; set; } = new List<string>();
        public List<string> Attributes { get; set; } = new List<string>();
        public List<IndexedMethod> Methods { get; set; } = new List<IndexedMethod>();
        public List<IndexedProperty> Properties { get; set; } = new List<IndexedProperty>();
        public string FilePath { get; set; }
    }

    /// <summary>
    /// 用 Roslyn 语法树建立"类 / 方法 / 属性"索引。
    /// 只做语法级分析（不加载引用、不做语义绑定），老 non-SDK 工程也能直接跑。
    /// </summary>
    public class CodeIndex
    {
        public List<IndexedClass> Classes { get; } = new List<IndexedClass>();

        public static CodeIndex Build(IEnumerable<string> files)
        {
            var index = new CodeIndex();
            foreach (string file in files)
            {
                string text;
                try { text = File.ReadAllText(file); }
                catch { continue; }

                SyntaxTree tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Latest));
                SyntaxNode root = tree.GetRoot();

                foreach (ClassDeclarationSyntax cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                {
                    var info = new IndexedClass
                    {
                        Name = cls.Identifier.Text,
                        Namespace = cls.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString() ?? string.Empty,
                        FilePath = file
                    };

                    if (cls.BaseList != null)
                        info.BaseTypes.AddRange(cls.BaseList.Types.Select(t => t.Type.ToString()));

                    info.Attributes.AddRange(ReadAttributes(cls.AttributeLists));

                    foreach (MethodDeclarationSyntax m in cls.Members.OfType<MethodDeclarationSyntax>())
                    {
                        var method = new IndexedMethod
                        {
                            Class = cls.Identifier.Text,
                            Name = m.Identifier.Text,
                            ReturnType = m.ReturnType.ToString(),
                            Signature = BuildSignature(m),
                            Body = m.Body != null ? m.Body.ToString() : (m.ExpressionBody != null ? m.ExpressionBody.ToString() : string.Empty),
                            FilePath = file
                        };
                        method.Attributes.AddRange(ReadAttributes(m.AttributeLists));
                        foreach (ParameterSyntax p in m.ParameterList.Parameters)
                        {
                            method.Params.Add(new ParamSpecLite
                            {
                                Type = p.Type != null ? p.Type.ToString() : "object",
                                Name = p.Identifier.Text
                            });
                        }
                        info.Methods.Add(method);
                    }

                    foreach (PropertyDeclarationSyntax p in cls.Members.OfType<PropertyDeclarationSyntax>())
                    {
                        info.Properties.Add(new IndexedProperty
                        {
                            Type = p.Type.ToString(),
                            Name = p.Identifier.Text
                        });
                    }

                    index.Classes.Add(info);
                }
            }
            return index;
        }

        public IndexedClass FindClass(string name)
        {
            return Classes.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public IndexedMethod FindMethod(string methodName)
        {
            foreach (IndexedClass c in Classes)
            {
                IndexedMethod m = c.Methods.FirstOrDefault(x => string.Equals(x.Name, methodName, StringComparison.OrdinalIgnoreCase));
                if (m != null) return m;
            }
            return null;
        }

        private static IEnumerable<string> ReadAttributes(SyntaxList<AttributeListSyntax> lists)
        {
            return lists.SelectMany(l => l.Attributes).Select(a => a.ToString());
        }

        private static string BuildSignature(MethodDeclarationSyntax m)
        {
            string modifiers = string.Join(" ", m.Modifiers.Select(t => t.Text));
            string parameters = string.Join(", ", m.ParameterList.Parameters.Select(p =>
                (p.Type != null ? p.Type.ToString() : "") + " " + p.Identifier.Text));
            return string.Format("{0} {1} {2}({3})", modifiers, m.ReturnType.ToString(), m.Identifier.Text, parameters).Trim();
        }
    }
}