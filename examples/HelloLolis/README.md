# 示例：给 LolisChat 写一个模组

一个喝水计数器，示范了 `SetKnowledge`、`SetStateLine`、`RegisterTool`、`Listen`、`Suggest`、`Say`（其中的「点头」「鼓掌」动作，要安装动作模组才会做）；其余方法见 `LolisLink.cs` 和改装指南。

- `LolisLink.cs`：接入 LolisChat 用的一层薄封装。把整个文件复制进你的模组就能用，不用引用 LolisChat.dll；没有安装 LolisChat 时，什么都不会发生。
- `HelloPlugin.cs`：模组本体。
- `mod/info.lps`：VPet 用来识别模组的说明，请改成你自己的名字。

每个方法是什么意思、有什么限制：[改装指南的「插件协议」](../../docs/改装指南.md)。

## 运行示例

1. VPet 安装在哪里：参照仓库根目录的 `LolisChat.local.props.example`，写一份 `LolisChat.local.props`（安装在 Steam 默认位置的不用写）。
2. 编译：`dotnet build examples/HelloLolis -c Release`。
3. 在 VPet 的 `mod` 文件夹里新建一个 `HelloLolis`，放进 `mod/info.lps`；再在里面新建 `plugin` 文件夹，放进 `bin/Release/HelloLolis.dll`。
4. 打开 VPet，在 MOD 管理里启用它、启用代码插件，重启 VPet。
5. 在聊天里发 `/调试 mod接口`，可以看到它登记了什么。菜单栏「自定」里会多一项「喝了一杯水」。

不打开 VPet 也能检查它接得对不对：`bash tests/PluginRig/mods.sh`。
