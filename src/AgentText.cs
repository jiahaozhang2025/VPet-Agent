using System;
using System.Collections.Generic;

namespace VPetCompanion;

internal enum AgentLanguage { English, SimplifiedChinese, TraditionalChinese }

internal static class AgentText
{
    public static AgentLanguage FromVPet(string? language) => language?.ToLowerInvariant() switch
    {
        "zh-hans" or "zh-cn" or "zh-sg" => AgentLanguage.SimplifiedChinese,
        "zh-hant" or "zh-tw" or "zh-hk" or "zh-mo" => AgentLanguage.TraditionalChinese,
        _ => AgentLanguage.English
    };

    public static string Text(this AgentLanguage language, string english)
    {
        if (language == AgentLanguage.English || !Chinese.TryGetValue(english, out var translation))
            return english;
        return language == AgentLanguage.SimplifiedChinese ? translation.Simplified : translation.Traditional;
    }

    public static string CultureTag(this AgentLanguage language) => language switch
    {
        AgentLanguage.SimplifiedChinese => "zh-CN",
        AgentLanguage.TraditionalChinese => "zh-TW",
        _ => "en-US"
    };

    public static string ConnectionMessage(this AgentLanguage language, string message)
    {
        if (language == AgentLanguage.English) return message;
        if (Chinese.ContainsKey(message)) return language.Text(message);
        // The optional Python reader includes user-defined SSH names and paths in these messages.
        const string connecting = "Connecting to ", ssh = "SSH unavailable: ";
        const string folder = " sessions folder unavailable", unavailable = " unavailable";
        if (message.StartsWith(connecting, StringComparison.Ordinal))
            return string.Format(language.Text("Connecting to {0}"), message[connecting.Length..]);
        if (message.StartsWith(ssh, StringComparison.Ordinal))
            return string.Format(language.Text("SSH unavailable: {0}"), message[ssh.Length..]);
        if (message.EndsWith(folder, StringComparison.Ordinal))
            return string.Format(language.Text("{0} sessions folder unavailable"), language.Text(message[..^folder.Length]));
        if (message.EndsWith(unavailable, StringComparison.Ordinal))
            return string.Format(language.Text("{0} unavailable"), language.Text(message[..^unavailable.Length]));
        return message;
    }

    private static readonly Dictionary<string, (string Simplified, string Traditional)> Chinese = new(StringComparer.Ordinal)
    {
        ["Switch to Agent mode"] = ("切换至助手模式", "切換至助手模式"),
        ["Switch to Play mode"] = ("切换至游玩模式", "切換至遊玩模式"),
        ["VPet · Agent mode"] = ("VPet · 助手模式", "VPet · 助手模式"),
        ["VPet agent status"] = ("VPet 助手状态", "VPet 助手狀態"),
        ["Sessions…"] = ("会话…", "工作階段…"),
        ["Follow"] = ("跟随应用", "跟隨應用程式"),
        ["Follow Codex"] = ("跟随 Codex", "跟隨 Codex"),
        ["Follow Claude Code"] = ("跟随 Claude Code", "跟隨 Claude Code"),
        ["Stay here"] = ("固定位置", "固定位置"),
        ["Color palette…"] = ("配色…", "配色…"),
        ["Zoom…"] = ("缩放…", "縮放…"),
        ["Minimize to taskbar"] = ("最小化到任务栏", "最小化至工作列"),
        ["Exit VPet"] = ("退出 VPet", "結束 VPet"),

        ["Waiting for you"] = ("等你回复", "等你回覆"),
        ["Thinking…"] = ("正在思考…", "正在思考…"),
        ["Writing code…"] = ("正在编写代码…", "正在撰寫程式碼…"),
        ["Running a command…"] = ("正在运行命令…", "正在執行命令…"),
        ["Waiting for output…"] = ("正在等待输出…", "正在等待輸出…"),
        ["Writing a reply…"] = ("正在写回复…", "正在撰寫回覆…"),
        ["Using a tool…"] = ("正在使用工具…", "正在使用工具…"),
        ["Finished!"] = ("完成了！", "完成了！"),
        ["Working…"] = ("正在工作…", "正在工作…"),
        ["Check connection"] = ("请检查连接", "請檢查連線"),
        ["Click again to open Claude"] = ("再次单击打开 Claude", "再次點擊開啟 Claude"),
        ["Click again to open ChatGPT"] = ("再次单击打开 ChatGPT", "再次點擊開啟 ChatGPT"),

        ["{0} sessions"] = ("{0} 会话", "{0} 工作階段"),
        ["{0} waiting · {1} working"] = ("{0} 个等待 · {1} 个运行中", "{0} 個等待中 · {1} 個執行中"),
        ["No active sessions"] = ("没有活跃会话", "沒有進行中的工作階段"),
        ["No active sessions."] = ("没有活跃会话。", "沒有進行中的工作階段。"),
        ["Needs input"] = ("需要输入", "需要輸入"),
        ["Working"] = ("运行中", "執行中"),
        ["Status unknown"] = ("状态未知", "狀態未知"),
        ["Local"] = ("本机", "本機"),
        ["Open session"] = ("打开会话", "開啟工作階段"),
        ["Attach in terminal"] = ("在终端中连接", "在終端機中連接"),
        ["Resume in terminal"] = ("在终端中继续", "在終端機中繼續"),
        ["Could not open this session."] = ("无法打开此会话。", "無法開啟此工作階段。"),
        ["Open the Codex desktop app."] = ("请打开 Codex 桌面应用。", "請開啟 Codex 桌面應用程式。"),
        ["Invalid session ID."] = ("会话 ID 无效。", "工作階段 ID 無效。"),
        ["Open Claude Desktop for this profile first."] = ("请先用此配置打开 Claude Desktop。", "請先以此設定檔開啟 Claude Desktop。"),
        ["The session folder is unavailable."] = ("无法访问会话文件夹。", "無法存取工作階段資料夾。"),
        ["Connecting to Claude Code…"] = ("正在连接 Claude Code…", "正在連線至 Claude Code…"),
        ["Reconnecting to Claude Code…"] = ("正在重新连接 Claude Code…", "正在重新連線至 Claude Code…"),
        ["Check the Claude pet connection settings."] = ("请检查 Claude 桌宠的连接设置。", "請檢查 Claude 桌寵的連線設定。"),
        ["Could not read Claude Code sessions"] = ("无法读取 Claude Code 会话", "無法讀取 Claude Code 工作階段"),
        ["Local sessions unavailable"] = ("无法访问本机会话", "無法存取本機工作階段"),
        ["Connecting to local sessions"] = ("正在连接本机会话", "正在連線至本機工作階段"),
        ["Connecting to {0}"] = ("正在连接 {0}", "正在連線至 {0}"),
        ["SSH unavailable: {0}"] = ("无法通过 SSH 连接 {0}", "無法透過 SSH 連線至 {0}"),
        ["{0} sessions folder unavailable"] = ("无法访问 {0} 的会话文件夹", "無法存取 {0} 的工作階段資料夾"),
        ["{0} unavailable"] = ("无法访问 {0}", "無法存取 {0}"),

        ["VPet-Agent settings"] = ("VPet-Agent 设置", "VPet-Agent 設定"),
        ["In Agent mode the pet shows what this app is doing. Play mode is regular VPet."] =
            ("在助手模式下，桌宠会显示此应用的活动。游玩模式保留 VPet 的日常玩法。",
             "在助手模式下，桌寵會顯示此應用程式的活動。遊玩模式保留 VPet 的日常玩法。"),
        ["Reads turn records in {0}"] = ("读取此处的交互记录：{0}", "讀取此處的互動紀錄：{0}"),
        ["Uses the sources set up with claude_pet.py, including SSH hosts."] =
            ("使用 claude_pet.py 配置的来源，包括 SSH 主机。", "使用 claude_pet.py 設定的來源，包括 SSH 主機。"),
        ["Reads status records in {0}. For SSH sessions, see claude_pet.py in the setup guide."] =
            ("读取此处的状态记录：{0}。有关 SSH 会话，请参阅设置指南中的 claude_pet.py。",
             "讀取此處的狀態紀錄：{0}。如需 SSH 工作階段，請參閱設定指南中的 claude_pet.py。"),
        ["Could not save which app to follow."] = ("无法保存要跟随的应用。", "無法儲存要跟隨的應用程式。"),
        ["Could not save the pet’s movement preference."] = ("无法保存桌宠的移动设置。", "無法儲存桌寵的移動設定。"),
        ["Close"] = ("关闭", "關閉"),

        ["VPet color palette"] = ("VPet 配色", "VPet 配色"),
        ["Color palette"] = ("配色", "配色"),
        ["_Pet"] = ("桌宠", "桌寵"),
        ["Pet preset"] = ("桌宠预设", "桌寵預設"),
        ["Reset colors"] = ("重置颜色", "重設色彩"),
        ["Pet color preview"] = ("桌宠配色预览", "桌寵配色預覽"),
        ["Character"] = ("角色", "角色"),
        ["Speech bubble"] = ("状态气泡", "狀態泡泡"),
        ["Cancel"] = ("取消", "取消"),
        ["Save palette"] = ("保存配色", "儲存配色"),
        ["Hair"] = ("头发", "頭髮"),
        ["Eyes"] = ("眼睛", "眼睛"),
        ["Fabric"] = ("布料", "布料"),
        ["Bow & skirt"] = ("蝴蝶结和裙子", "蝴蝶結和裙子"),
        ["Background"] = ("背景", "背景"),
        ["Outline"] = ("边框", "邊框"),
        ["Text"] = ("文字", "文字"),
        ["Kitten"] = ("小猫", "小貓"),
        ["Purple"] = ("紫色", "紫色"),
        ["Green"] = ("绿色", "綠色"),
        ["Orange"] = ("橙色", "橘色"),
        ["Original"] = ("原版", "原版"),
        ["Choose {0} color"] = ("选择{0}颜色", "選擇{0}色彩"),
        ["{0} hex color"] = ("{0}的十六进制颜色", "{0}的十六進位色碼"),
        ["Use #RRGGBB for each color."] = ("每个颜色请使用 #RRGGBB 格式。", "各色彩請使用 #RRGGBB 格式。"),
        ["Could not save the palette."] = ("无法保存配色。", "無法儲存配色。"),

        ["VPet zoom"] = ("VPet 缩放", "VPet 縮放"),
        ["_Pet and dialogue zoom"] = ("桌宠和对话框缩放", "桌寵與對話框縮放"),
        ["Pet and dialogue zoom"] = ("桌宠和对话框缩放", "桌寵與對話框縮放"),
        ["Done"] = ("完成", "完成"),
        ["Reset to 100%"] = ("重置为 100%", "重設為 100%")
    };
}
