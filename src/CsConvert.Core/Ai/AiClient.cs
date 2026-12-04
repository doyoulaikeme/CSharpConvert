using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CsConvert.Ai
{
    public class ChatMessage
    {
        public string Role { get; set; }
        public string Content { get; set; }

        public ChatMessage() { }
        public ChatMessage(string role, string content) { Role = role; Content = content; }
    }

    public class AiException : Exception
    {
        public AiException(string message) : base(message) { }
    }

    /// <summary>
    /// 两种协议：Ollama 原生（/api/chat）和 OpenAI 兼容（/chat/completions）。
    /// 不用任何 SDK，内网网关改路径、改鉴权头时直接改这里。
    /// </summary>
    public class AiClient : IDisposable
    {
        private readonly AiSettings _settings;
        private readonly HttpClient _http;

        public AiClient(AiSettings settings)
        {
            _settings = settings;
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(30, settings.TimeoutSeconds)) };
        }

        public string Endpoint
        {
            get
            {
                return _settings.IsOllama
                    ? _settings.NormalizedBaseUrl() + "/api/chat"
                    : _settings.NormalizedBaseUrl() + "/chat/completions";
            }
        }

        public async Task<string> ChatAsync(IReadOnlyList<ChatMessage> messages, CancellationToken ct)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Post, Endpoint))
            {
                if (!_settings.IsOllama && !string.IsNullOrWhiteSpace(_settings.ApiKey))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);

                string payload = _settings.IsOllama
                    ? BuildOllamaPayload(messages)
                    : BuildOpenAiPayload(messages);

                req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

                HttpResponseMessage resp;
                try
                {
                    resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw new AiException("请求超时或被取消，检查 BaseUrl 是否可达、模型是否已加载");
                }
                catch (HttpRequestException ex)
                {
                    throw new AiException("连接失败：" + ex.Message + "。本地模型请确认 ollama serve 已启动");
                }

                using (resp)
                {
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new AiException(DescribeError((int)resp.StatusCode, body));

                    return _settings.IsOllama ? ParseOllama(body) : ParseOpenAi(body);
                }
            }
        }

        public async Task<List<string>> ListModelsAsync(CancellationToken ct)
        {
            string url = _settings.IsOllama
                ? _settings.NormalizedBaseUrl() + "/api/tags"
                : _settings.NormalizedBaseUrl() + "/models";

            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (!_settings.IsOllama && !string.IsNullOrWhiteSpace(_settings.ApiKey))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);

                using (HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode) throw new AiException(DescribeError((int)resp.StatusCode, body));

                    var list = new List<string>();
                    using (JsonDocument doc = JsonDocument.Parse(body))
                    {
                        if (doc.RootElement.TryGetProperty("models", out JsonElement models))
                            foreach (JsonElement m in models.EnumerateArray())
                                if (m.TryGetProperty("name", out JsonElement n)) list.Add(n.GetString());

                        if (doc.RootElement.TryGetProperty("data", out JsonElement data))
                            foreach (JsonElement m in data.EnumerateArray())
                                if (m.TryGetProperty("id", out JsonElement id)) list.Add(id.GetString());
                    }
                    return list;
                }
            }
        }

        private string BuildOllamaPayload(IReadOnlyList<ChatMessage> messages)
        {
            var arr = new List<object>();
            foreach (ChatMessage m in messages) arr.Add(new { role = m.Role, content = m.Content });

            return JsonSerializer.Serialize(new
            {
                model = _settings.Model,
                messages = arr,
                stream = false,
                options = new { temperature = (double)_settings.Temperature, num_predict = _settings.MaxTokens }
            });
        }

        private string BuildOpenAiPayload(IReadOnlyList<ChatMessage> messages)
        {
            var arr = new List<object>();
            foreach (ChatMessage m in messages) arr.Add(new { role = m.Role, content = m.Content });

            return JsonSerializer.Serialize(new
            {
                model = _settings.Model,
                messages = arr,
                stream = false,
                temperature = (double)_settings.Temperature,
                max_tokens = _settings.MaxTokens
            });
        }

        private static string ParseOllama(string body)
        {
            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                if (doc.RootElement.TryGetProperty("message", out JsonElement msg) &&
                    msg.TryGetProperty("content", out JsonElement content))
                    return content.GetString();
                throw new AiException("Ollama 返回结构里没有 message.content：" + Truncate(body));
            }
        }

        private static string ParseOpenAi(string body)
        {
            using (JsonDocument doc = JsonDocument.Parse(body))
            {
                if (doc.RootElement.TryGetProperty("choices", out JsonElement choices) &&
                    choices.GetArrayLength() > 0)
                {
                    JsonElement first = choices[0];
                    if (first.TryGetProperty("message", out JsonElement msg) &&
                        msg.TryGetProperty("content", out JsonElement content))
                        return content.GetString();
                }
                throw new AiException("接口返回结构里没有 choices[0].message.content：" + Truncate(body));
            }
        }

        private static string DescribeError(int status, string body)
        {
            string tail = Truncate(body);
            switch (status)
            {
                case 401: return "401 鉴权失败：Key 不对或没带 Authorization 头。" + tail;
                case 403: return "403 无权限：Key 没有该模型/接口的访问权限。" + tail;
                case 404: return "404 路径不对：检查 BaseUrl 是否包含 /v1 或 /api/v3。" + tail;
                case 429: return "429 限流或额度用尽。" + tail;
                default:
                    if (status >= 500) return status + " 服务端错误，稍后重试。" + tail;
                    return status + " 请求失败。" + tail;
            }
        }

        private static string Truncate(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= 300 ? s : s.Substring(0, 300) + "...";
        }

        public void Dispose()
        {
            _http.Dispose();
        }
    }
}