# 示例：给 LolisChat 写一个 mod

一个喝水计数器，示范了 `SetKnowledge`、`SetStateLine`、`RegisterTool`、`Listen`、`Suggest`、`Say`（其中的「点头」「鼓掌」动作要装动作包才会做）；其余方法见 `LolisLink.cs` 和改装指南。

- `LolisLink.cs`：接 LolisChat 的薄壳。整个文件抄进你的 mod 就能用，不用引用 LolisChat.dll；没装 LolisChat 时什么都不发生。
- `HelloPlugin.cs`：mod 本体。
- `mod/info.lps`：VPet 认 mod 用的说明，改成你自己的名字。

每个方法是什么意思、有什么限制：[改装指南的「插件协议」](../../docs/改装指南.md)。

## 跑起来

1. VPet 装在哪：照仓库根目录的 `LolisChat.local.props.example` 写一份 `LolisChat.local.props`（装在 Steam 默认位置的不用写）。
2. 编译：`dotnet build examples/HelloLolis -c Release`。
3. 在 VPet 的 `mod` 文件夹里建一个 `HelloLolis`，放进 `mod/info.lps`；再在里面建 `plugin` 文件夹，放进 `bin/Release/HelloLolis.dll`。
4. 打开 VPet，在 MOD 管理里启用它、启用代码插件，重启 VPet。
5. 聊天里发 `/调试 mod接口`，能看到它登记了什么。菜单栏「自定」里多一项「喝了一杯水」。

不开 VPet 也能看它接得对不对：`bash tests/PluginRig/mods.sh`。
