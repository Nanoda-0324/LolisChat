using System;
using LolisChat.Core;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 一个功能 = 一个模块。入口只负责按清单启动，模块之间不直接引用，靠 host.Events 通信。
    ///
    /// 生命周期（由 LolisChatPlugin 驱动）：
    ///   1. RegisterTools —— 对话循环建好之前调用，往工具表里加自己的工具（工具表定下后不再变，保住缓存）；
    ///   2. Start —— 对话循环、实况、事件中心都就绪后调用：订事件、挂实况片段、起定时器；
    ///   3. Dispose —— VPet 退出时按启动的逆序调用。
    /// 任一步抛异常只会让这个模块缺席，写日志，不连累别的模块。
    /// </summary>
    internal interface ILolisModule : IDisposable
    {
        /// <summary>日志里的名字。</summary>
        string Name { get; }

        /// <summary>聊天模式的工具（桌宠气泡那边）。</summary>
        void RegisterTools(ToolRegistry tools) { }

        /// <summary>工作台的工具（全套干活工具、MCP）。</summary>
        void RegisterWorkTools(ToolRegistry tools) { }

        void Start(LolisChatPlugin host);
    }
}
