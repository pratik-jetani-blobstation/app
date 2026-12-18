using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace WorklogDesktop
{
    /// <summary>
    /// 100% Free Localhost-Only Ollama hook (http://127.0.0.1:11434).
    /// Strictly optional, off by default, never connects to cloud APIs or paid endpoints.
    /// </summary>
    public static class LocalOllamaClient
    {
        public static Dictionary<string, object> ProbeAndRefine(string model, string rawStandupOrBrag, string mode)
        {
            var res = new Dictionary<string, object> { { "ok", false }, { "text", "" }, { "error", "" } };
            try
            {
                string m = string.IsNullOrWhiteSpace(model) ? "llama3.2" : model.Trim();
                string prompt = mode == "brag"
                    ? "Rewrite the developer achievements below into crisp, factual appraisal bullet points without inventing any numbers:\n\n" + rawStandupOrBrag
                    : "Polish this engineering EOD standup into 4 concise bullets keeping every timestamp, PR, and issue accurate:\n\n" + rawStandupOrBrag;

                var js = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                var payload = new Dictionary<string, object>
                {
                    { "model", m },
                    { "prompt", prompt },
                    { "stream", false }
                };
                byte[] body = Encoding.UTF8.GetBytes(js.Serialize(payload));

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/generate");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string raw = sr.ReadToEnd();
                    var parsed = js.Deserialize<Dictionary<string, object>>(raw);
                    if (parsed != null && parsed.ContainsKey("response"))
                    {
                        res["ok"] = true;
                        res["text"] = Convert.ToString(parsed["response"]).Trim();
                        return res;
                    }
                }
                res["error"] = "Empty response from local Ollama.";
            }
            catch (Exception ex)
            {
                res["error"] = "Local Ollama not reachable on 127.0.0.1:11434 (" + ex.Message + ")";
            }
            return res;
        }
    }
}
