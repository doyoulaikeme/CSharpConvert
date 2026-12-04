using System.Collections.Generic;

namespace CsConvert.Ai
{
    /// <summary>翻译用的提示词。硬规则写在系统提示里，比"你是资深架构师"有用。</summary>
    public static class PromptTemplates
    {
        public const string TranslateSystem = @"你是把 .NET 遗留代码迁移到 Java 的工程师。你只做一件事：把一个 C# 方法体改写成等价的 Java 方法体。

硬规则：
1. 只输出方法体内的语句，不要输出方法签名、不要输出 package/import、不要用 markdown 代码块包裹。
2. 保持原逻辑与执行顺序，不要顺手优化，不要合并分支，不要删掉异常处理。
3. 只能用 JDK 8 自带的类型：java.util.*、java.time.*、java.math.*、java.util.regex.*。不要引用任何未声明的第三方类（Hutool、Guava、Lombok 都不行）。
4. 数据库访问写成调用 mapper 方法的伪代码注释 + 抛出 UnsupportedOperationException，不要臆造 Mapper 接口名。
5. 原代码里看不懂的第三方调用，用 // TODO: 原调用 xxx 保留，并抛 UnsupportedOperationException，不要猜。
6. 日期用 java.time，金额用 java.math.BigDecimal，字符串比较用 equals，判空用 x == null。
7. 入参对象的字段只能通过 getter 访问（例如 req.getUserName()），不要直接写字段名。
8. 不要输出中文解释，注释只能是简短的 // 说明。";

        public static string BuildTranslateUser(string signature, string dotnetBody, string stackName,
            string availableFields, IList<string> ruleIssues)
        {
            string hint = string.Empty;
            if (ruleIssues != null && ruleIssues.Count > 0)
                hint = @"
规则引擎没把握的地方（请重点处理）：
" + string.Join("\n", ruleIssues) + "\n";

            return @"目标栈：" + stackName + @"
目标方法签名（不要重复输出签名，只输出方法体）：
" + signature + @"

入参对象可用的字段（只能引用这些，不要臆造其它 getter）：
" + (string.IsNullOrWhiteSpace(availableFields) ? "(无字段)" : availableFields) + @"
" + hint + @"
原始 C# 方法体：
```csharp
" + dotnetBody + @"
```

请输出对应的 Java 方法体语句。";
        }

        public static List<ChatMessage> Build(string signature, string dotnetBody, string stackName,
            string availableFields, IList<string> ruleIssues = null)
        {
            return new List<ChatMessage>
            {
                new ChatMessage("system", TranslateSystem),
                new ChatMessage("user", BuildTranslateUser(signature, dotnetBody, stackName, availableFields, ruleIssues))
            };
        }

        public const string RepairSystem = @"你是 Java 编译错误修复工程师。用户会给你一个编译不过的 Java 文件和 javac 的报错，你要返回修好之后的完整文件。

硬规则：
1. 只返回完整文件内容，从 package 行开始，不要 markdown 代码块，不要任何解释。
2. 只改编译错误相关的行，方法体里的业务逻辑、注释、@AI-BEGIN/@AI-END 标记全部原样保留。
3. 缺 import 就补 import；类型不匹配就改类型；缺 getter/setter 就在类里补。
4. 不确定业务语义时，用最小改动让它能编译：返回默认值、抛 UnsupportedOperationException 都行，但不要删除方法。
5. 不要新增第三方依赖。";

        public static string BuildRepairUser(string fileName, string errors, string fileContent)
        {
            return @"文件名：" + fileName + @"

javac 报错：
" + errors + @"

当前文件内容：
```java
" + fileContent + @"
```

请返回修复后的完整文件。";
        }

        public static List<ChatMessage> BuildRepair(string fileName, string errors, string fileContent)
        {
            return new List<ChatMessage>
            {
                new ChatMessage("system", RepairSystem),
                new ChatMessage("user", BuildRepairUser(fileName, errors, fileContent))
            };
        }
    }
}