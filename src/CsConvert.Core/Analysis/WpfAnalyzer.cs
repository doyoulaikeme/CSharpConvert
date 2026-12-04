using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CsConvert.Ir;

namespace CsConvert.Analysis
{
    /// <summary>
    /// WPF 适配器：解析 XAML 控件树、Binding 与 Command，再回查 ViewModel / code-behind 里的实现。
    /// </summary>
    public class WpfAnalyzer
    {
        public void Analyze(ProjectIr ir, List<string> xamlFiles, List<string> csFiles)
        {
            CodeIndex index = CodeIndex.Build(csFiles);

            foreach (string file in xamlFiles)
            {
                XDocument doc;
                try { doc = XDocument.Load(file); }
                catch { continue; }

                XElement root = doc.Root;
                if (root == null) continue;

                string className = Attr(root, "Class") ?? Path.GetFileNameWithoutExtension(file);
                string simple = className.Contains(".")
                    ? className.Substring(className.LastIndexOf('.') + 1)
                    : className;

                var page = new PageSpec
                {
                    Name = simple,
                    Title = Attr(root, "Title") ?? simple,
                    Route = "/" + WinFormsAnalyzer.ToKebab(simple.Replace("Window", string.Empty).Replace("View", string.Empty).Replace("Page", string.Empty)),
                    SourceFile = file
                };

                foreach (XElement child in root.Elements())
                {
                    ControlNode node = Convert(child, index, page);
                    if (node != null) page.Controls.Add(node);
                }

                ir.Pages.Add(page);
            }

            // ViewModel 里的公开方法导出为服务
            foreach (IndexedClass cls in index.Classes)
            {
                if (!cls.Name.EndsWith("ViewModel", StringComparison.OrdinalIgnoreCase)) continue;

                var service = new ServiceSpec { Class = cls.Name, Namespace = cls.Namespace };
                foreach (IndexedMethod m in cls.Methods)
                {
                    if (m.Name == "NotifyPropertyChanged" || m.Name.StartsWith("set_") || m.Name.StartsWith("get_")) continue;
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
            }
        }

        private static ControlNode Convert(XElement element, CodeIndex index, PageSpec page)
        {
            string local = element.Name.LocalName;
            if (local.Contains('.')) return null;  // Grid.RowDefinitions 之类的附加语法

            var node = new ControlNode
            {
                Type = local,
                Name = Attr(element, "Name"),
                Text = Attr(element, "Text") ?? Attr(element, "Content") ?? Attr(element, "Header")
            };

            string command = Attr(element, "Command");
            if (!string.IsNullOrWhiteSpace(command))
            {
                node.Command = command.Trim('{', '}', ' ').Replace("Binding", string.Empty).Trim();
                string handlerName = node.Command;
                string methodName = handlerName.EndsWith("Command", StringComparison.OrdinalIgnoreCase)
                    ? handlerName.Substring(0, handlerName.Length - "Command".Length)
                    : handlerName;
                IndexedMethod method = index.FindMethod(methodName) ?? index.FindMethod(handlerName);
                if (method != null)
                {
                    page.Actions.Add(new ActionSpec
                    {
                        Id = method.Name,
                        Name = method.Name,
                        Control = node.Name ?? node.Type,
                        Event = "Command",
                        Signature = method.Signature,
                        Body = method.Body,
                        ReturnType = method.ReturnType,
                        Route = "/api/" + page.Name.ToLowerInvariant() + "/" + Naming.Kebab(methodName)
                    });
                }
            }

            string click = Attr(element, "Click");
            if (!string.IsNullOrWhiteSpace(click))
            {
                string handlerName = click.Trim('{', '}', ' ').Replace("Binding", string.Empty).Trim();
                IndexedMethod method = index.FindMethod(handlerName);
                node.EventName = "Click";
                node.Handler = handlerName;
                page.Actions.Add(new ActionSpec
                {
                    Id = handlerName,
                    Name = handlerName,
                    Control = node.Name ?? node.Type,
                    Event = "Click",
                    Signature = method?.Signature,
                    Body = method?.Body,
                    ReturnType = method?.ReturnType ?? "void",
                    Route = "/api/" + page.Name.ToLowerInvariant() + "/" + WinFormsAnalyzer.ToKebab(handlerName)
                });
            }

            foreach (XElement child in element.Elements())
            {
                ControlNode childNode = Convert(child, index, page);
                if (childNode != null) node.Children.Add(childNode);
            }

            return node;
        }

        private static string Attr(XElement element, string localName)
        {
            XAttribute attr = element.Attributes().FirstOrDefault(a => a.Name.LocalName == localName);
            return attr?.Value;
        }
    }
}