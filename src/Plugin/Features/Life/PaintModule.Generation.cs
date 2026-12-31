using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using LolisChat.Kernel.Showcase;
using LolisChat.Kernel.Voice;
using LolisChat.Features.Dialogue;

namespace LolisChat.Plugin
{
    /// <summary>画画模块的一部分：真的出图：问账房、发请求、记账、下载存盘（出了图就不再为这张重发请求）、试画、风格提示词、用哪个接口。</summary>
    internal sealed partial class PaintModule
    {
        /// <summary>出一张图存下来，返回路径；出错抛异常。只管画和记账，不动她那边的状态。</summary>
        /// <param name="reference">带上的图（走 /images/edits）：临摹的参考图，或者上一步的过程图。</param>
        /// <param name="copy">reference 是临摹的参考图（提示词换成临摹那句）。</param>
        /// <param name="stage">分步画的哪一步（sketch / color / final）；草稿、涂色用过程质量、存进「过程」文件夹。随手画画的是 doodle：换一份提示词，也用过程质量。</param>
        /// <param name="budget">先问账房要一张图的额度（没额度抛 OverBudgetException）；设置页「试画」是他自己点的，不算。</param>
        private async Task<string> GenerateAsync(PaintConfig cfg, string idea, string typedKey = null, string prefix = "画_", string reference = null, bool copy = false, string stage = null, bool budget = true)
        {
            string day = budget ? _k.Budget.Use(CostKind.Image, stage != null ? "画画·" + PaintLogic.StageWord(stage) : prefix == "画_" ? "画画" : prefix.TrimEnd('_')) : null;
            bool mayCharge = false;
            try { return await GenerateCoreAsync(cfg, idea, typedKey, prefix, reference, copy, stage, value => mayCharge = value).ConfigureAwait(false); }
            catch (Exception) when (!mayCharge)
            {
                if (budget) _k.Budget.Refund(CostKind.Image, day);
                throw;
            }
            catch (Exception ex) when (ex is not PaidImageLostException)
            {
                throw new InvalidOperationException("出图结果不明，请先核对账单", ex);
            }
        }

        /// <summary>接口已经出了图（钱花了），但图没拿到手（下载、存盘重试了还是失败）。额度不退，也不许为了这张再发一次请求。</summary>
        private sealed class PaidImageLostException : Exception
        {
            public PaidImageLostException(string message, Exception inner) : base(message, inner) { }
        }

        private async Task<string> GenerateCoreAsync(PaintConfig cfg, string idea, string typedKey, string prefix, string reference, bool copy, string stage, Action<bool> setMayCharge)
        {
            var now = _k.Clock.Now;
            string template = File.Exists(_promptPath) ? File.ReadAllText(_promptPath, Encoding.UTF8) : PaintLogic.DefaultPrompt;
            string what = copy ? PaintLogic.CopyIdea(idea) : idea;
            bool doodle = stage == PaintLogic.DoodleStage;
            string prompt = doodle ? PaintLogic.BuildPrompt(PaintLogic.DoodlePrompt, what, now) : stage != null ? PaintLogic.StagePrompt(template, what, now, stage, reference != null) : PaintLogic.BuildPrompt(template, what, now);
            // 熟练度：画得越多（他点的 ♥ 也算）提示词里越不是「还在学」
            try { if (_host.Skills?.Invoke().paint is Skill skill) prompt = Proficiency.ApplyToPaintPrompt(prompt, skill.Level); } catch { }
            bool process = stage == "sketch" || stage == "color";
            string quality = (process || doodle) && !string.IsNullOrWhiteSpace(cfg.StageQuality) ? cfg.StageQuality.Trim() : cfg.Quality;
            var (endpoint, _, key, why) = Route(_host, cfg, typedKey);
            if (why != null) throw new InvalidOperationException(why);
            if (reference != null) endpoint = PaintLogic.EditsEndpoint(endpoint);
            var guard = DeepSeekClient.Privacy;
            string outgoing = guard?.ActiveFor(endpoint) == true ? PrivacyGuard.Scrub(prompt, guard.Config) : prompt;
            if (reference != null && guard?.BlockImagesFor(endpoint) == true) throw new InvalidOperationException("隐私防护开着「禁止传图」，带图的这一步不画");

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Max(30, cfg.TimeoutSeconds)));
            HttpRequestMessage req;
            if (reference == null)
            {
                var body = new JsonObject { ["model"] = cfg.Model, ["prompt"] = outgoing, ["size"] = cfg.Size, ["quality"] = quality, ["n"] = 1 };
                req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            }
            else
            {
                // 临摹：把参考图一起发给 /images/edits（multipart）
                var form = new MultipartFormDataContent();
                form.Add(new StringContent(cfg.Model), "model");
                form.Add(new StringContent(outgoing), "prompt");
                form.Add(new StringContent(cfg.Size), "size");
                form.Add(new StringContent(quality), "quality");
                form.Add(new StringContent("1"), "n");
                var img = new ByteArrayContent(await File.ReadAllBytesAsync(reference, cts.Token).ConfigureAwait(false));
                img.Headers.ContentType = new MediaTypeHeaderValue(LolisChat.Features.Abilities.SeeImageTool.MimeOf(Path.GetExtension(reference)) ?? "image/png");
                form.Add(img, "image", "reference" + Path.GetExtension(reference).ToLowerInvariant());
                req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = form };
            }
            using var _req = req;
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            Log.Write($"画画：开画（{cfg.Model} {cfg.Size} {quality} → {PrivacyGuard.HostOf(endpoint)}）" + (stage != null ? "，" + PaintLogic.StageWord(stage) : "") + (reference != null ? (copy ? "，临摹 " : "，接着画 ") + Path.GetFileName(reference) : ""));
            // 只在发送这一步判断连接有没有建起来，下载图片时断网不能退生成额度。
            HttpResponseMessage resp;
            setMayCharge(true);
            try { resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false); }
            catch (Exception ex) when (DeepSeekClient.NeverSent(ex)) { setMayCharge(false); throw; }
            using var response = resp;
            // 只认明确拒绝。超时、服务端异常与缺损回包都不能证明没出图。
            if ((int)resp.StatusCode is 400 or 401 or 402 or 403 or 404 or 405 or 413 or 415 or 422 or 429)
                setMayCharge(false);
            // 失败原因会进日志、气泡和上次失败记录，不能把接口回显的密钥或提示词一起带过去。
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"出图接口 HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
            string text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

            var (b64, url) = PaintLogic.ParseImage(text);
            if (b64 == null && url == null) throw new InvalidOperationException("接口没返回图片");
            // 到这里接口已经出图（这张的钱花了）：先记账；后面下载、存盘出错只重试下载和存盘，绝不为这张再发一次出图请求
            var (tin, tout) = PaintLogic.ParseUsage(text);
            double cost = PaintLogic.Cost(cfg, tin, tout);
            _host.Ledger.RecordCost(cfg.Model, tin, tout, cost, cfg.Currency, "paint-image");
            string path;
            try
            {
                byte[] png = b64 != null ? CheckImage(Convert.FromBase64String(b64)) : await DownloadAsync(url).ConfigureAwait(false);
                string dir = process ? Path.Combine(OutDir(cfg), "过程") : OutDir(cfg);
                Directory.CreateDirectory(dir);
                path = PaintLogic.OutputPath(dir, now, process ? PaintLogic.StageWord(stage) + "_" : prefix);
                AtomicFile.Swap(path, png, tmp => File.Move(tmp, path));
                try { File.WriteAllText(Path.ChangeExtension(path, ".txt"), (idea ?? PaintLogic.FallbackIdea) + "\n\n" + prompt, new UTF8Encoding(false)); } catch { }
                Log.Write($"画画：画好了 {path}（{png.Length / 1024} KB，{(_k.Clock.Now - now).TotalSeconds:0} 秒，输入 {tin} / 输出 {tout} token，约 {cost:0.####} {cfg.Currency}）");
            }
            catch (Exception ex)
            {
                Log.Write($"画画：接口出了图（已记账 约 {cost:0.####} {cfg.Currency}），但没拿到手：{Txt.Brief(ex.Message, 160)}");
                throw new PaidImageLostException("已出图，但没能下载并保存：" + ex.Message, ex);
            }
            lock (_sync)
            {
                if (_state.TryReload() && (_state.Value.ErrorNotified || _state.Value.LastError != null))
                {
                    _state.Value.LastError = null;
                    _state.Value.ErrorNotified = false;
                    _state.Save();
                }
            }
            return path;
        }

        private static byte[] CheckImage(byte[] bytes)
        {
            var data = bytes.AsSpan();
            if (data.Length < 12 || data.StartsWith(new byte[] { 137, 80, 78, 71 }) &&
                !data.EndsWith(new byte[] { 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130 }))
                throw new InvalidDataException("图片数据不完整");
            PaintImage.Decode(bytes);
            return bytes;
        }

        /// <summary>下载接口给的图片地址：每次单独限时 60 秒，失败隔一会儿再试，最多三次（接口那头已经收过钱，下载值得多试几次）。</summary>
        private async Task<byte[]> DownloadAsync(string url)
        {
            for (int i = 1; ; i++)
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    return CheckImage(await _http.GetByteArrayAsync(url, cts.Token).ConfigureAwait(false));
                }
                catch (Exception ex) when (i < 3 && (ex is HttpRequestException || ex is TaskCanceledException || ex is IOException))
                {
                    Log.Write($"画画：下载图片第 {i} 次没成（{Txt.Brief(ex.Message, 80)}），{i * 3} 秒后再试");
                    await Task.Delay(TimeSpan.FromSeconds(i * 3)).ConfigureAwait(false);
                }
            }
        }

        /// <summary>设置页「试画一张」：真的出图、真的花钱，但不算她画的（不进实况、不举给他看）。</summary>
        private async Task<string> TestAsync(PaintConfig cfg, string typedKey)
        {
            if (!_brush.Wait(0)) throw new InvalidOperationException("她正在画，等这张画完再试");
            try { return await GenerateAsync(cfg, null, typedKey, "试画_", budget: false).ConfigureAwait(false); }
            finally { _brush.Release(); }
        }
    }
}
