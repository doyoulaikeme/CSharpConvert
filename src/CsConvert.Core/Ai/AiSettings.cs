using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CsConvert.Ai
{
    /// <summary>AI 连接配置，保存在 %APPDATA%\CsConvertJava\ai.json，Key 用 DPAPI 加密后落盘。</summary>
    public class AiSettings
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CsConvertJava.AiKey.v1");

        public string Provider { get; set; } = "ollama";     // ollama / openai / ark / deepseek / custom
        public string BaseUrl { get; set; } = "http://127.0.0.1:11434";
        public string Model { get; set; } = "qwen2.5-coder:14b";

        /// <summary>内存中的明文 Key，不参与序列化。</summary>
        [JsonIgnore]
        public string ApiKey { get; set; } = "";

        /// <summary>落盘字段：dpapi:base64。老版本明文 Key 读取时自动兼容，下次保存即加密。</summary>
        [JsonPropertyName("apiKey")]
        public string ApiKeyStored { get; set; } = "";

        /// <summary>Key 来自环境变量时不写盘，避免把临时 Key 固化到配置里。</summary>
        [JsonIgnore]
        public bool KeyFromEnvironment { get; set; }

        public decimal Temperature { get; set; } = 0.2m;
        public int MaxTokens { get; set; } = 4096;
        public int TimeoutSeconds { get; set; } = 300;

        [JsonIgnore]
        public bool IsOllama
        {
            get { return string.Equals(Provider, "ollama", StringComparison.OrdinalIgnoreCase); }
        }

        public static string ConfigPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "CsConvertJava");
                return Path.Combine(dir, "ai.json");
            }
        }

        public static readonly Dictionary<string, string> Presets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ollama", "http://127.0.0.1:11434" },
            { "lmstudio", "http://127.0.0.1:1234/v1" },
            { "vllm", "http://127.0.0.1:8000/v1" },
            { "ark", "https://ark.cn-beijing.volces.com/api/v3" },      // 豆包（火山方舟）
            { "deepseek", "https://api.deepseek.com/v1" },
            { "siliconflow", "https://api.siliconflow.cn/v1" },
            { "dashscope", "https://dashscope.aliyuncs.com/compatible-mode/v1" },
            { "zhipu", "https://open.bigmodel.cn/api/paas/v4" },
            { "openai", "https://api.openai.com/v1" },
            { "custom", "" }
        };

        public static AiSettings Load()
        {
            AiSettings settings = new AiSettings();
            if (File.Exists(ConfigPath))
            {
                try
                {
                    settings = JsonSerializer.Deserialize<AiSettings>(File.ReadAllText(ConfigPath)) ?? settings;
                }
                catch { /* 配置损坏就用默认值 */ }
            }

            settings.ApiKey = Decrypt(settings.ApiKeyStored);
            settings.ApplyEnvironment();
            return settings;
        }

        public void ApplyEnvironment()
        {
            string p = Environment.GetEnvironmentVariable("CSCONVERT_AI_PROVIDER");
            if (!string.IsNullOrWhiteSpace(p)) Provider = p;
            string u = Environment.GetEnvironmentVariable("CSCONVERT_AI_URL");
            if (!string.IsNullOrWhiteSpace(u)) BaseUrl = u;
            string m = Environment.GetEnvironmentVariable("CSCONVERT_AI_MODEL");
            if (!string.IsNullOrWhiteSpace(m)) Model = m;
            string k = Environment.GetEnvironmentVariable("CSCONVERT_AI_KEY");
            if (!string.IsNullOrWhiteSpace(k))
            {
                ApiKey = k;
                KeyFromEnvironment = true;
            }
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            if (!KeyFromEnvironment)
                ApiKeyStored = Encrypt(ApiKey);

            var options = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, options), new UTF8Encoding(false));
        }

        // ---------- DPAPI ----------

        private static string Encrypt(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return string.Empty;
            byte[] data = Encoding.UTF8.GetBytes(plain);
            byte[] cipher = ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
            return "dpapi:" + Convert.ToBase64String(cipher);
        }

        private static string Decrypt(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return string.Empty;
            if (!stored.StartsWith("dpapi:", StringComparison.Ordinal))
                return stored;   // 兼容老版本的明文 Key

            try
            {
                byte[] cipher = Convert.FromBase64String(stored.Substring(6));
                byte[] data = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch
            {
                // 换了 Windows 账户 / 机器，DPAPI 解不开：当成没配 Key，让用户重填
                return string.Empty;
            }
        }

        public string NormalizedBaseUrl()
        {
            string url = (BaseUrl ?? string.Empty).TrimEnd('/');
            if (IsOllama) return url;
            if (!url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) && !url.Contains("/api/v3"))
                url += "/v1";
            return url;
        }

        public string MaskedKey()
        {
            if (string.IsNullOrEmpty(ApiKey)) return "(未配置)";
            if (ApiKey.Length <= 8) return "****";
            return ApiKey.Substring(0, 4) + "****" + ApiKey.Substring(ApiKey.Length - 4);
        }
    }
}