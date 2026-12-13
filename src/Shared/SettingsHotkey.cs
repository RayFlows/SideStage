/*
 * 文件职责：在当前交互桌面注册用于打开高级设置的 Windows 全局热键。宿主与代理共用组合键校验和注册规则。
 * 生命周期：绑定归单个宿主句柄所有。换键先申请新组合，成功后才释放旧组合，
 * 因此与其他软件发生冲突时，用户仍可使用原来的入口。
 */
using System.Runtime.InteropServices;

namespace SideStage.Input;

internal sealed class SettingsHotkey
{
    internal const Keys Default = Keys.Control | Keys.Alt | Keys.S;

    /// <summary>观看/控制模式切换键。与设置键同样使用修饰组合，避免被游戏等程序当成单独按键占用。</summary>
    internal const Keys WatchModeDefault = Keys.Control | Keys.Shift | Keys.W;
    private const int FirstId = 0x5341, SecondId = 0x5342;
    private readonly int _firstId;
    private readonly int _secondId;
    private int _id;
    private nint _owner;
    private Keys _keys;

    /// <summary>默认实例占用第一组消息编号。</summary>
    internal SettingsHotkey() : this(FirstId, SecondId) { }

    /// <summary>
    /// 同一窗口可能有多个快捷键实例；编号必须互不相同，否则后注册的组合会因编号冲突失败。
    /// 每个实例仍在自己的两个编号间轮换，以便丢弃换键前排队的旧通知。
    /// </summary>
    private SettingsHotkey(int firstId, int secondId)
    {
        _firstId = firstId;
        _secondId = secondId;
    }

    /// <summary>为观看模式切换单独分配一组编号，可和安全地与前一个实例共存于同一窗口。</summary>
    internal static SettingsHotkey ForWatchMode() => new(0x5343, 0x5344);

    /// <summary>仅接受可显示、可直接录入的组合，避免在主桌面拦截打字。F12 由 Windows 保留。</summary>
    internal static bool IsAllowed(Keys keys)
    {
        Keys key = keys & Keys.KeyCode;
        Keys modifiers = keys & Keys.Modifiers;
        if ((modifiers & ~(Keys.Control | Keys.Alt | Keys.Shift)) != 0) return false;
        if (key is >= Keys.F1 and <= Keys.F11) return true;
        return (modifiers & (Keys.Control | Keys.Alt)) != 0
            && (key is >= Keys.A and <= Keys.Z or >= Keys.D0 and <= Keys.D9);
    }

    /// <summary>统一设置行、日志和工具提示的键名，包括主键盘数字键。</summary>
    internal static string Describe(Keys keys)
    {
        if (keys == Keys.None) return "未设置";
        var names = new List<string>(4);
        if (keys.HasFlag(Keys.Control)) names.Add("Ctrl");
        if (keys.HasFlag(Keys.Alt)) names.Add("Alt");
        if (keys.HasFlag(Keys.Shift)) names.Add("Shift");
        Keys key = keys & Keys.KeyCode;
        names.Add(key is >= Keys.D0 and <= Keys.D9 ? ((int)(key - Keys.D0)).ToString() : key.ToString());
        return string.Join(" + ", names);
    }

    /// <summary>尝试占用系统组合并禁止按住连发。新注册失败时保持旧句柄、编号和按键完整。</summary>
    internal bool TryBind(nint owner, Keys keys)
    {
        if (keys == Keys.None) { Release(); return true; }
        if (owner == 0 || !IsAllowed(keys)) return false;
        if (_owner == owner && _keys == keys) return true;
        uint flags = 0x4000; // MOD_NOREPEAT
        if (keys.HasFlag(Keys.Alt)) flags |= 1;
        if (keys.HasFlag(Keys.Control)) flags |= 2;
        if (keys.HasFlag(Keys.Shift)) flags |= 4;
        int id = _id == _firstId ? _secondId : _firstId;
        if (!RegisterHotKey(owner, id, flags, (uint)(keys & Keys.KeyCode))) return false;
        Release();
        (_owner, _id, _keys) = (owner, id, keys);
        return true;
    }

    /// <summary>只处理当前注册的编号，忽略换键前已排队或其他控件使用的消息。</summary>
    internal bool Matches(nint id) => _id != 0 && id == _id;

    /// <summary>退出、清空快捷键或重建窗口前立即归还系统组合。</summary>
    internal void Release()
    {
        if (_id != 0) UnregisterHotKey(_owner, _id);
        (_owner, _id, _keys) = (0, 0, Keys.None);
    }

    /// <summary>请求 Windows 把组合键匹配消息发送给指定窗口。</summary>
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    /// <summary>释放本窗口拥有的一个组合键注册。</summary>
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
