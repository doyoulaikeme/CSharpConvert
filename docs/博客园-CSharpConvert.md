# CSharpConvert：把 .NET 老项目翻成 Spring Boot，我怎么把"不花 token"的比例做到 76%~100%

CSharpConvert 是我写的第二个迁移工具，托管在 [GitHub](https://github.com/doyoulaikeme/CSharpConvert)，MIT 协议，30 个源文件、约 7,100 行 C#，跑在 .NET Framework 4.8 上。

一句话：**它把 WinForms / WPF / ASP.NET（MVC、Web API、.NET Core）工程读成一份中间表示，用模板生成 Spring Boot + Vue3 骨架，再把业务方法体逐方法翻成 Java，翻完自动 `mvn compile` 校验，不过就自己修。**

先说结论，因为它决定了这个工具该怎么用：

- 界面、实体、DTO、CRUD、配置、页面骨架全部模板生成，**可复现、可 diff、不花 token**；
- 业务方法先过一遍规则转译器（纯语法改写），只有"宁愿不转也不敢转错"的那种才交给模型；
- 六个样例实测，**自动翻译率 0%~100%，其中 ServiceDemo 是 16/16 全自动、零 token、编译通过**；
- 翻不动的会明确写 `FAIL + 原因`，不假装成功。

先看一眼界面：

![CSharpConvert 主界面](https://cdn.jsdelivr.net/gh/doyoulaikeme/CSharpConvert@main/docs/screenshot-main.png)

*图 1：左侧三张卡片填参数（源工程 / 输出与目标栈 / AI 模型），右侧一条操作栏加一个日志面板，执行顺序是 ① 扫描分析 → ② 生成骨架 → ③ AI 翻译 → ④ 编译校验。*

## 下载

三种形态，同一份二进制（.NET Framework 4.8 / Windows x64）：

| 形态 | 文件 | 体积 | SHA-256 | 说明 |
|---|---|---|---|---|
| 常规安装包 | [CSharpConvert-Setup-1.0.0.exe](https://github.com/doyoulaikeme/CSharpConvert/releases/download/v1.0.0/CSharpConvert-Setup-1.0.0.exe) | 6.6 MB | `9bda5642d187183ef45a7d91f244a082ea8c6e6a4834f40a9eb83885a2caea35` | 已有 .NET 4.8；装到 Program Files，带开始菜单、桌面快捷方式、卸载项 |
| 内置运行时 | [CSharpConvert-Setup-1.0.0-with-dotnet48.exe](https://github.com/doyoulaikeme/CSharpConvert/releases/download/v1.0.0/CSharpConvert-Setup-1.0.0-with-dotnet48.exe) | 122.2 MB | `efda984c46d2c635d0c0ce92a5c856c734319debc5d15cd50ba312497dd79307` | Win7 SP1、内网无外网；缺 .NET 4.8 自动静默安装 |
| 便携版 | [CSharpConvert-win-x64-v1.0.zip](https://github.com/doyoulaikeme/CSharpConvert/releases/download/v1.0.0/CSharpConvert-win-x64-v1.0.zip) | 7.8 MB | `e5d71320ab64a978667196377bbab52fd28612947f292a4cc11c1fae20d60f0a` | 解压双击 `启动.bat`，不写注册表 |

校验：`certutil -hashfile 文件名 SHA256`，与上表一致即可。安装包未做代码签名，部分杀软会误报，这是免费的代价。

**用之前先知道一件事**：生成的 Java 工程要编译，本机得有 **JDK（8 或 17，跟目标栈对齐）+ Maven 3.6+**。工具本身只负责生成代码和调 `mvn compile`，不替你装环境；没有 Maven 时第 ④ 步会直接告诉你找不到 `pom.xml` 或编译超时。

国内直连 GitHub 慢，在链接前加 `https://ghproxy.net/`（或 `gh-proxy.com`、`ghfast.top`）即可，第三方代理，随时可能失效。

## 一、为什么写这个

我在做 HIS（医院信息系统）维护，手上是十年以上的 .NET 老项目：WinForms 一大片、几个 WPF、加上 MVC 和后来补的 Web API。最近半年，甲方口径变成了"新系统要走 Java + 信创"，于是"这套 C# 怎么办"就成了每周都要回答的问题。

真正劝退的不是翻译本身，是三件事：

- **AI 直接整包翻译，产出没人敢接手**。喂一个 `.cs` 进去要一个 `.java` 出来，看着能跑，但字段名、分层、事务边界全变了，评审时说不清哪一行是机器猜的。
- **全靠人工翻，量太大**。一个中等规模的子系统，业务方法几百个，纯人工三个月，翻完还得重写前端。
- **"跑通"和"正确"是两件事**。模型给的代码编译通过只能说明语法对，业务语义对不对，得靠 golden test 双跑——而这个前提是代码结构可读、可对照。

所以我定的路线是反过来的：**先把确定的部分用模板和规则做完，把不确定的部分标出来，最后才让模型去填那几个洞。** 这样每一步都有据可查，翻了多少、为什么没翻、谁该接手，报告里写得清清楚楚。

## 二、它做什么，不做什么

**做**：业务逻辑层的逐方法翻译 + 编译闭环；UI 层不做"翻译"，做"控件树 → 页面规格 → 模板生成"。

**不做**：整项目一键机器翻译。理由上面说了——没人愿意接手"能跑但没人看得懂"的 Java；而且 C# 和 Java 长得像，反而容易掩盖语义差异（属性事件、`async/await`、LINQ、EF 变更跟踪、`decimal` 精度）。

三种源工程我按难度排了序，这张表比任何说明文档都有用：

| 源工程 | 适配器 | 难度 | 实际表现 |
|---|---|---|---|
| ASP.NET Web API | `AspNetAnalyzer` | 最易 | Controller → `@RestController` 基本 1:1，路由/动词/入参可直接映射 |
| WPF | `WpfAnalyzer` | 中 | MVVM 天然分层，`Binding`/`Command` 直接对应 Vue 的 `v-model`/方法 |
| WinForms | `WinFormsAnalyzer` | 最难 | 逻辑与 UI 事件混写，得先"逻辑下沉"到 Service 再迁 |
| WebForms | — | 不建议 | PostBack / ViewState 在 Java 侧没有对应物，重写比迁移便宜 |

如果你手上的项目是 WebForms，看到这里就可以停了，这个工具帮不了你。

## 三、流水线：一条 IR 串起四步

```
源工程 (.sln / .csproj / *.cs / *.xaml)
   ├─ ProjectLoader   类型探测（WinForms / WPF / Web / 类库）
   ├─ *Analyzer       按类型分派的分析器
   ├─ CodeIndex       Roslyn 语法级索引（类/方法/属性/特性/参数）
   ├─ SqlExtractor    Roslyn 字面量抽取内联 SQL（沿 + 拼接链求值）
   └─ SqlDialect      T-SQL → MySQL 自动改写
   ▼
ProjectIr（Pages / Apis / Services / Models / Sqls / Unsupported）
   ├─ SpringBootGenerator   pom、Application、Result、yml、DTO、Service、Controller、Mapper
   ├─ VuePageWriter         控件树 → Vue3 + Element Plus 页面
   └─ ReportWriter          迁移评估报告
   ▼
Java 骨架（Service 方法体留 // @AI-BEGIN 标记）
   ├─ CodeTranslator   逐方法替换标记之间的内容
   └─ CompileFixer     mvn 报错 → 回喂模型 → 复编（最多 N 轮）
   ▼
mvn compile 通过 / 错误写进 reports/compile_errors.txt
```

中间那层 IR 是整个设计的地基。没有它，"分析"和"生成"就绑死在一起，改一个 WinForms 控件的映射要动分析器；有了它，分析器只吐规格，生成器只认规格，两边可以分开测、分开改，也才能先出一份**只读的迁移评估报告**让你判断"这工程到底值不值得迁"。

## 四、几个我认为值钱的设计决定

### 4.1 模板和 AI 用标记解耦，重跑幂等

生成的 Service 方法体长这样：

```java
public Object login(LoginFormRequest req) {
    // @AI-BEGIN login
    // 原始 C#: btnLogin_Click（btnLogin.Click）
    // private void btnLogin_Click(...) { ... }   ← 整段原文以注释保留，供模型阅读
    // @AI-END login
}
```

翻译只改标记之间的内容，标记外一个字都不动。带来的好处很实在：重新 `gen` 不会冲掉已翻译的代码；想重翻某个方法就 `--only login`；模型返回垃圾就整段丢弃、保留 TODO 桩，而不是把工程写坏。

### 4.2 SQL 方言转换先"打码"

T-SQL 转 MySQL 最容易出的 bug 是把字符串里的东西当语法处理：`'a@b.com'` 里的 `@` 被当成参数、`'2020-01-01'` 里的连字符被当函数名。所以顺序是：**先把字符串字面量和注释替换成占位符，只在代码区做替换，最后还原。**

函数里带嵌套括号（`CONVERT(varchar(10), GETDATE(), 120)`）不能靠正则切参数，改成配对括号解析 + 参数切分。主流改写覆盖面：

| 类别 | T-SQL | MySQL |
|---|---|---|
| 时间 | `GETDATE()` `SYSDATETIME()` | `NOW()` |
| 自增 | `SCOPE_IDENTITY()` `@@IDENTITY` | `LAST_INSERT_ID()` |
| 空值 | `ISNULL(a,b)` | `IFNULL(a,b)` |
| 条件 | `IIF(a,b,c)` | `IF(a,b,c)` |
| 拼接 | `CONVERT(varchar(10), t, 120)` | `DATE_FORMAT(t, '%Y-%m-%d')`（按 style 码映射） |
| 分页 | `TOP n` / `OFFSET..FETCH` | `LIMIT n` / `LIMIT..OFFSET` |
| 标识符 | `[dbo].[sys_user]` | `` `sys_user` `` |
| 参数 | `@name` | `#{name}` |
| 噪音 | `WITH(NOLOCK)` `SET NOCOUNT ON` `GO` | 删除 |

`EXEC` / `MERGE` / `PIVOT` / `OUTPUT` / `#临时表` / `TRY_CAST` / `FOR XML` 这些没有等价物，一条都不瞎改，全部记成 warning 标"需人工确认"。

### 4.3 `SqlConnection` 那套形状，规则直接出 JdbcTemplate

医疗项目里大量方法长这样：`using (SqlConnection)` + `SqlCommand` + `AddWithValue` + `ExecuteNonQuery/ExecuteScalar/ExecuteReader`。这个形状是固定的，交给模型纯属浪费：

| C# 写法 | 生成的 Java |
|---|---|
| `cmd.ExecuteNonQuery()` | `jdbcTemplate.update(sql, 参数...)` |
| `cmd.ExecuteScalar()` | `jdbcTemplate.queryForObject(sql, Integer.class, 参数...)` |
| `ExecuteReader()` + `new Account{...}` | `queryForList` → 取第 0 行 → setter 组装 |
| `ExecuteReader()` + `while(reader.Read())` | `queryForList` → for 组装 `List<Account>` |

顺带把四件事一起做掉：T-SQL→MySQL 方言、`@name` 按 `AddWithValue` 顺序换成 JDBC 的 `?`、`reader["col"]` 按目标字段类型生成强转、`conn.Open()/using` 这类管道代码直接消失。

实测产物（WinForms 样例，零 token）：

```java
public Account findByLoginName(String loginName) {
    List<Map<String, Object>> rows = jdbcTemplate.queryForList(
            "SELECT id, login_name, password, locked FROM sys_user WHERE login_name = ? AND deleted = 0", loginName);
    if (rows.isEmpty()) return null;
    Map<String, Object> row = rows.get(0);
    Account bean = new Account();
    bean.setId(((Number) row.get("id")).intValue());
    bean.setLoginName(String.valueOf(row.get("login_name")));
    bean.setLocked(((Number) row.get("locked")).intValue() != 0);
    return bean;
}
```

### 4.4 编译自愈：错误解析比提示词重要

`mvn compile` 失败时，Maven 的报错格式在 Windows 上会变成 `/D:/...` 这种带盘的路径，直接拿来做正则匹配会全部落空。做法是：先按 `[ERROR] 文件:[行,列] 消息` 解析，路径对不上就按文件名回找，每轮最多 4 个文件、每个 7000 字符回喂，只接受"像完整 Java 文件"的返回，覆盖写、再编译，最多 N 轮，没改动就停。

```powershell
csconvert translate --out D:\convert-out\demo --fix 2      # 翻译后自动自愈 2 轮
csconvert translate --out D:\convert-out\demo --fix 0      # 只翻译，不自愈
csconvert translate --out D:\convert-out\demo --force      # 忽略已翻标记，重翻
csconvert repair    --out D:\convert-out\demo --rounds 3   # 只对已有工程自愈
```

机器上没有可用模型，我写了个 `tools/mock_fixer.py` 假装模型：它从提示词里认出文件名，把预置的"正确版本"原样返回。往生成工程里塞一行 `return NOT_DEFINED_NAME;` 造错后：

```
第 1 轮自愈：发现 2 条错误，涉及 1 个文件
已重写 BillingService.java
结果：编译通过，轮次 1，重写文件 1
```

这条链路（报错解析 → 组提示 → 覆盖写 → 复编）是真跑通的，不是"代码写了没试"。

### 4.5 前端依赖全部钉死版本

vue 3.4.38 / vue-router 4.3.3 / element-plus 2.7.8 / axios 1.7.7 / vite 5.4.0 / @vitejs/plugin-vue 5.1.0。

脚手架要的是"今天能装、半年后还能装"。`^` 会在镜像源元数据不一致时解析到不同版本，然后在别人的机器上 npm install 报一堆 peer 错误——迁移交付物最忌讳这个。

## 五、实测：不接模型能翻到多少

六个样例全部跑 `scan → gen → translate（模型地址填 127.0.0.1:1，即"不可达"）→ mvn compile`。也就是说下面这些数字全是**规则引擎**干出来的：

| 样例 | 待翻译 | 规则 | SQL 转译 | 事件转前端 | 失败 | 自动翻译率 | `mvn compile` |
|---|---|---|---|---|---|---|---|
| `ServiceDemo` | 16 | 14 | 0 | 2 | 0 | **100%** | 通过 |
| `WinFormsDemo` | 13 | 0 | 6 | 4 | 3 | **76%** | 通过 |
| `WpfDemo` | 4 | 0 | 0 | 3 | 1 | 75% | 通过 |
| `NetCoreDemo` | 9 | 1 | 0 | 5 | 3 | 66% | 通过 |
| `MvcDemo` | 4 | 1 | 0 | 0 | 3 | 25% | 通过 |
| `WebApiDemo` | 3 | 0 | 0 | 0 | 3 | 0%（配模型后 100%） | 通过 |

`ServiceDemo` 里 `BillingService.java` 的实际产物，一个 token 没花：

```java
public List<String> splitTags(String text) {
    return java.util.Arrays.stream(text.split(java.util.regex.Pattern.quote(",")))
            .filter(t -> t.length() > 0).map(t -> t.trim())
            .collect(java.util.stream.Collectors.toList());
}

public List<String> cleanTags(List<String> tags) {
    List<String> result = new java.util.ArrayList<>();
    for (String t : tags) {
        if (!(t == null || (t).trim().isEmpty())) {
            result.add(t.trim());
        }
    }
    return result;
}
```

失败的那几个方法，原因都是"Java 里没有对应物"：`SqlConnection/DataTable`、`ViewBag`、`async`。报告里逐条写理由，交给模型或人工。

配了模型之后 `WebApiDemo` 那 3 个委托方法（`_repo.Search(...)`）由模型填完并编译通过，说明"规则拿不准 → 模型"这一步是真接通的：

```
模型翻译 PatientApiService.java :: list（命中不可自动转换的写法：\b_\w+\s*[\.=]）
完成：规则 0 / SQL 0 / 前端 0 / 模型 3 / 失败 0 / 共 3
自动翻译率：100%（3/3），其中 0 个未花 token
编译校验：通过
```

**注意最后那句"其中 0 个未花 token"**——自动翻译率 100% 不等于零成本。这两个指标必须分开报，否则很容易自欺欺人。

## 六、AI 只是兜底工位

默认连本地 Ollama（`127.0.0.1:11434`，`qwen2.5-coder:14b`），也能切豆包方舟、DeepSeek、硅基流动、DashScope、智谱、OpenAI、LM Studio、vLLM 或自定义地址：

```powershell
csconvert ai init            # 生成 %APPDATA%\CsConvertJava\ai.json
csconvert ai test            # 探活
csconvert translate --out out\java-demo --provider ark --key 你的key --model doubao-seed-1-6-250615
```

也能用环境变量临时覆盖：`CSCONVERT_AI_PROVIDER` / `CSCONVERT_AI_URL` / `CSCONVERT_AI_MODEL` / `CSCONVERT_AI_KEY`。

API Key 用 **Windows DPAPI（CurrentUser 作用域 + 项目自定义熵）** 加密落盘，配置里看到的是 `"apiKey": "dpapi:AQAAANCMnd8BFdER..."`，拿到别的机器或别的 Windows 账户都解不开。三个细节值得说：旧版明文 Key 读进来会自动加密；换了账户解不开时按"未配置"处理而不是崩掉；Key 来自环境变量时不写盘，避免把临时 Key 固化进配置。

**不配模型，前面四步照常跑**，只是翻不动的方法留 TODO 桩并记 FAIL。这一点很关键——内网、涉密、甲方不准数据出网的项目，用的就是纯规则那条路。

## 七、踩过的坑（都是真踩的）

**① 输出目录带 `#` 号，前端 `npm run build` 必挂。** 我项目路径就是 `D:\C#ConvertJava`，一开始把产物生成到 `out\...`，`vite build` 报 `Failed to resolve import "/src/main.js"`，把 `index.html` 改成相对路径也救不回来——Vite/Rollup 把工程路径当 URL 解析了。现在 `gen` 会主动打一行提示：

```
提示：输出路径含 # 号，前端 Vite 构建会失败，建议输出到不含 # 的目录
```

Java 侧不受影响，含 `#` 的路径下 `mvn compile` 照样过。所以我的习惯是输出到 `D:\convert-out\xxx`。

**② net48 没法 self-contained 单文件。** 想要"双击就能跑、不装运行时"，只能把 .NET 4.8 离线包打进安装器（那 122 MB 就是它）。想真正免运行时，得把工程迁到 .NET 8——这又和"跟老项目同环境、方便直接引用业主的 C# 代码"冲突，权衡之后选了 net48。

**③ DataGridView 的列名要靠猜。** `HeaderText` 和 `DataPropertyName` 拿不到时，只能按首行数据推断，生成的中文列会退化成 `field4` 之类的名字，留一个人工对的坑。这一点没辙，源工程本身就是"设计器里随手拖出来的"。

**④ MVC 的 `ViewBag` 是硬边界。** 它在 Java 侧没有对应物，规则一律判死；`<form asp-action="Login">` 这种能映射到真实路由的，会把路由写进前端按钮，不再重复生成同名接口。

## 八、它做不到什么

1. **UI 是语义映射，不是像素还原**。自定义绘制（`OnPaint`）、第三方控件、复杂布局，改动量最大；生成的页面比白纸起步快，但别指望零改动。
2. **方言转换有边界**：`EXEC` / `MERGE` / `PIVOT` / `OUTPUT` / `#临时表` / `TRY_CAST` / `FOR XML` 只记 warning，不瞎改。
3. **SQL 方法转译"认形状"**：那四种固定形状能直出 `JdbcTemplate`，多表 JOIN 后字段对不上、存储过程、事务/批量，仍会落到模型或人工。
4. **报表替换是"给代码不是给版式"**：水晶报表/Grid++/FastReport 判定为"替换"，生成的是导出接口 + 导出按钮（EasyExcel / OpenPDF），原来的分组、页眉页脚、子报表排版要按字段重排。
5. **模型给的代码以编译通过为最低门槛**，业务正确性要靠 golden test 双跑，工具不替你保证。
6. **单方法超上下文预算会被截断**，得先拆方法。
7. **Razor 只抽"看得见的东西"**：`@if/@foreach`、`Html.Partial`、Tag Helper 动态属性不翻译。
8. **表结构、索引、数据不迁**——那是 [DBConvertDB](https://github.com/doyoulaikeme/DBConvertDB) 的活。两个工具一个搬数据、一个搬代码，思路是同一套。

## 九、上手

```powershell
# 1. 只读扫描，产出 IR 和迁移报告（不改任何东西，第一步就该跑这个）
csconvert.exe scan samples\WinFormsDemo --out out\project-ir.json

# 2. 生成 Spring Boot 骨架
csconvert.exe gen samples\WinFormsDemo --out D:\convert-out\java-demo --stack java8 --package com.example.his

# 3. 逐方法翻译（翻译完自动跑一次 mvn compile）
csconvert.exe translate --out D:\convert-out\java-demo --provider ark --key 你的key --model doubao-seed-1-6-250615

# 4. 单独复验
csconvert.exe verify --out D:\convert-out\java-demo --timeout 240
```

图形界面是同样四步，按钮顺序就是 ①②③④。**先跑 `scan` 看报告再决定要不要往下走**，这是我强烈建议的习惯：扫一份十年老项目大概几十秒，报告里会告诉你多少页面、多少事件、多少条内联 SQL、哪些能力只能人工——比开会讨论"这项目能不能迁"快得多。

样例里的 `ServiceDemo` 最适合第一次试：不接模型也能 100% 翻完并编译通过，能立刻确认"环境没问题、链路是通的"。

## 十、打包给别人用

自己用和给别人用是两回事。交付物最后是三种形态 + 一份风险提示：

- **常规安装包**（6.6 MB）：装到 `Program Files`，带开始菜单/桌面快捷方式/卸载项；
- **内置运行时安装包**（122 MB）：安装前检测 `NDP\v4\Full\Release`，缺 .NET 4.8 时静默安装，适合内网和 Win7 SP1；
- **便携版 zip**（7.8 MB）：解压双击 `启动.bat`，不写注册表，`启动.bat` 会先检查运行时再拉 GUI。

安装前会先弹一页**风险须知**（`安装前须知.txt`），把五件事写死在用户看到界面前：

1. 源码会被发送到你自己配置的模型服务（如果配了云端模型），内网项目请用本地模型或不配模型；
2. 生成目录会被覆盖写，别指向有手工改动的目录；
3. 编译通过≠业务正确；
4. 需要 JDK 与 Maven，且版本要与目标栈匹配；
5. 未签名，杀软可能误报；MIT 协议，不提供任何担保。

安装包和图标都是脚本化的：`installer\CSharpConvert.iss` 用 Inno Setup 6 编译，`tools\make-icon.ps1` 生成 7 个尺寸的 ICO（16/24 放大字母去掉箭头保证像素清晰，32 以上加箭头），嵌入两个 exe、窗口标题栏和安装器。发版流程就是 `publish.ps1` → 打 zip → ISCC 编两个安装包 → 出 `SHA256SUMS.txt`。

## 十一、项目信息

- 仓库：[github.com/doyoulaikeme/CSharpConvert](https://github.com/doyoulaikeme/CSharpConvert)（MIT）
- 版本：v1.0.0，Windows x64，.NET Framework 4.8
- 技术栈：Roslyn（语法分析）、WPF（界面）、Spring Boot 2.7.18/3.2.5 + Vue3 + Element Plus（生成目标）
- 姊妹项目：[DBConvertDB](https://github.com/doyoulaikeme/DBConvertDB)（12 种数据库互迁 + 校验）

如果这个工具对你有用，star 一下就行。有具体场景（尤其是 WinForms 那种逻辑和界面混写的）想聊，评论区说，这类问题我基本都踩过。
---

## 附：粘贴到博客园时的三个字段

**标题**（备选）：CSharpConvert：把 .NET 老项目翻成 Spring Boot，我怎么把"不花 token"的比例做到 76%~100%

**摘要**：一个 net48 写的 .NET → Spring Boot 迁移工具：Roslyn 扫描出中间表示，模板生成骨架，规则转译业务方法，模型只兜底，最后 `mvn compile` 自动校验并自愈。六个样例实测自动翻译率 0%~100%，`ServiceDemo` 16/16 全自动、零 token。附三种安装形态与风险提示。

**标签**：C#、.NET、Java、Spring Boot、代码迁移、Roslyn、AI
