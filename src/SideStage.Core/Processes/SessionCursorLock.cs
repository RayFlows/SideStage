/*
 * 文件职责：传输子会话的单点鼠标限制，将桌面像素映射到宿主 RDP 画面。
 * 零位移请求只查询状态。响应的四个小端整数依次为相对桌面的 X、Y、桌面宽和高。
 * 全零表示当前可以自由移动指针。
 */
using System.Buffers.Binary;
using System.Drawing;

namespace SideStage.Core.Processes;

internal readonly record struct SessionCursorLock(int X, int Y, int Width, int Height)
{
    internal const int FrameSize = sizeof(int) * 4;

    /// <summary>写入完整快照，包括桌面尺寸，宿主缩放或滚动画面时可重新换算坐标。</summary>
    internal void Write(Span<byte> data)
    {
        BinaryPrimitives.WriteInt32LittleEndian(data, X);
        BinaryPrimitives.WriteInt32LittleEndian(data[4..], Y);
        BinaryPrimitives.WriteInt32LittleEndian(data[8..], Width);
        BinaryPrimitives.WriteInt32LittleEndian(data[12..], Height);
    }

    /// <summary>解析完整快照，拒绝半帧或桌面以外的锁点。</summary>
    internal static SessionCursorLock Read(ReadOnlySpan<byte> data)
    {
        if (data.Length != FrameSize) throw new InvalidDataException("鼠标锁点响应长度无效。");
        var state = new SessionCursorLock(BinaryPrimitives.ReadInt32LittleEndian(data),
            BinaryPrimitives.ReadInt32LittleEndian(data[4..]), BinaryPrimitives.ReadInt32LittleEndian(data[8..]),
            BinaryPrimitives.ReadInt32LittleEndian(data[12..]));
        if (state != default && (state.X < 0 || state.Y < 0 || state.X >= state.Width || state.Y >= state.Height))
            throw new InvalidDataException("子会话返回了桌面以外的鼠标锁点。");
        return state;
    }

    /// <summary>按实际 RDP 控件的屏幕坐标换算，保留窗口模式下偏离桌面中央的游戏锁点。</summary>
    internal Point? MapTo(Rectangle frame)
    {
        if (this == default || frame.Width <= 0 || frame.Height <= 0) return null;
        return new Point(frame.Left + (int)((long)X * frame.Width / Width),
            frame.Top + (int)((long)Y * frame.Height / Height));
    }
}
