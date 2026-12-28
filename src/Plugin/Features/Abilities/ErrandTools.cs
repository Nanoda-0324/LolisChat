using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>open_thing：按名字打开程序、文件夹、项目、网站。只收名字和他自己说的网址；直接开、出卡片还是先上网查由代码定。</summary>
    internal sealed class OpenThingTool : ITool
    {
        public const string ToolName = "open_thing";
        private readonly ErrandModule _errand;
        public OpenThingTool(ErrandModule errand) { _errand = errand; }

        public string Name => ToolName;
        public string Description => "在他电脑上打开程序、文件夹、项目或网站（只是你自己要读网页，用 read_webpage）。填名字，照他的叫法，没听过也照填：哪都没有时会上网查是什么。名字对得上不止一样、或者需要他点头时，会弹一张卡片等他点。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""name"":{""type"":""string"",""description"":""它叫什么，照他的叫法；他自己说了网址才填网址。别填路径、命令和你猜的网址""},""site"":{""type"":""string"",""description"":""你猜它是哪个网站，就填域名，系统会去核对；是程序、文件夹就不填""}},""required"":[""name""]}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct) => Task.Run(() => _errand.OpenAsync(ToolRegistry.Str(args, "name", ""), ToolRegistry.Str(args, "site", ""), ct), ct);
    }

    /// <summary>add_favorite：把一个网站记进他的收藏，或者撤掉刚记的。能记哪些由代码定。</summary>
    internal sealed class AddFavoriteTool : ITool
    {
        public const string ToolName = "add_favorite";
        private readonly ErrandModule _errand;
        public AddFavoriteTool(ErrandModule errand) { _errand = errand; }

        public string Name => ToolName;
        public string Description => "把一个网站记进他的收藏，下次他说名字就能直接打开；只是记下，不会打开。他自己给的网址、open_thing 说核对过的网站，可以直接记；只是搜来的，先问他，他点头了再记。他说刚记的不对，就换成对的再记一次；说不要了，undo 填 true。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""names"":{""type"":""string"",""description"":""他会怎么叫它，两三个，顿号隔开""},""site"":{""type"":""string"",""description"":""域名，照查到的或他说的填""},""undo"":{""type"":""boolean"",""description"":""撤掉刚记的那条""}}}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct) => Task.Run(() =>
            _errand.Keep(ToolRegistry.Str(args, "names", ""), ToolRegistry.Str(args, "site", ""), ToolRegistry.Flag(args, "undo")), ct);
    }

    /// <summary>look_screen：请他框一块屏幕给她看。弹不弹由代码定，看哪块由他框。</summary>
    internal sealed class LookScreenTool : ITool
    {
        public const string ToolName = "look_screen";
        private readonly ErrandModule _errand;
        public LookScreenTool(ErrandModule errand) { _errand = errand; }

        public string Name => ToolName;
        public string Description => "他想让你看他屏幕上的东西时用（「看看这个」「这个报错什么意思」）：弹出框选，请他框一块给你看，返回画面里有什么。框不框由他。已经存成文件的图用 see_image。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{}}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct) => _errand.LookAsync(ct);
    }

    /// <summary>set_timer：到点叫他。定、取消、看有哪些。</summary>
    internal sealed class SetTimerTool : ITool
    {
        public const string ToolName = "set_timer";
        private readonly ErrandModule _errand;
        public SetTimerTool(ErrandModule errand) { _errand = errand; }

        public string Name => ToolName;
        public string Description => "他要你过多久、或者到几点叫他时用（最长二十四小时）。minutes 和 at 填一个。也能取消、查看已经定的。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{""action"":{""type"":""string"",""enum"":[""set"",""cancel"",""list""],""description"":""不填就是 set""},""minutes"":{""type"":""number"",""description"":""多少分钟以后""},""at"":{""type"":""string"",""description"":""几点，24 小时制 HH:mm""},""note"":{""type"":""string"",""description"":""到点要提醒的事，几个字，没有就不填""},""which"":{""type"":""string"",""description"":""取消哪一个：编号或者那件事""}}}";

        public Task<string> ExecuteAsync(JsonElement args, CancellationToken ct)
        {
            double.TryParse(ToolRegistry.Str(args, "minutes", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out double minutes);
            return Task.FromResult(_errand.Timer(ToolRegistry.Str(args, "action", "set"), minutes, ToolRegistry.Str(args, "at"), ToolRegistry.Str(args, "note"), ToolRegistry.Str(args, "which")));
        }
    }
}
