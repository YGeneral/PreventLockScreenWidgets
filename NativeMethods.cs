using System.Runtime.InteropServices;

namespace PreventLockScreenWidgets;

/// <summary>
/// 作用：封装防锁屏工具所需的 Windows 系统 API 声明与数据结构，供保活服务通过 P/Invoke 调用。
/// 作者：破军
/// 创建时间：2026-12-10
/// </summary>
internal static class NativeMethods
{
    /// <summary>输入事件类型：鼠标事件。</summary>
    internal const uint InputMouse = 0;

    /// <summary>鼠标事件标志：移动鼠标；配合零位移可实现不移动光标的合成输入。</summary>
    internal const uint MouseEventMove = 0x0001;

    /// <summary>
    /// 执行状态标志，控制系统的空闲计时器与电源状态。
    /// 注意：ES_USER_PRESENT 已废弃，不能与 ES_CONTINUOUS 组合使用。
    /// </summary>
    [Flags]
    internal enum ExecutionState : uint
    {
        /// <summary>强制系统保持工作状态，重置系统空闲计时器。</summary>
        SystemRequired = 0x00000001,

        /// <summary>强制显示器保持开启，重置显示空闲计时器。</summary>
        DisplayRequired = 0x00000002,

        /// <summary>表示所设置的状态持续有效，直到显式清除。</summary>
        Continuous = 0x80000000
    }

    /// <summary>
    /// 声明当前线程的执行状态。
    /// 返回值为调用前的执行状态；返回 0 表示调用失败。
    /// 该状态按线程记账，设置与清除必须由同一线程调用。
    /// </summary>
    /// <param name="executionState">要设置的执行状态标志组合。</param>
    /// <returns>调用前的执行状态，0 表示失败。</returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint SetThreadExecutionState(ExecutionState executionState);

    /// <summary>鼠标输入结构，对应 Win32 的 MOUSEINPUT。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        /// <summary>鼠标水平位移量，零位移模式下为 0。</summary>
        public int Dx;

        /// <summary>鼠标垂直位移量，零位移模式下为 0。</summary>
        public int Dy;

        /// <summary>鼠标附加数据，本工具不使用。</summary>
        public uint MouseData;

        /// <summary>鼠标事件标志，本工具仅使用 MouseEventMove。</summary>
        public uint DwFlags;

        /// <summary>事件时间戳，0 表示由系统提供。</summary>
        public uint Time;

        /// <summary>与事件关联的附加信息，本工具不使用。</summary>
        public nint DwExtraInfo;
    }

    /// <summary>输入事件联合体，当前仅使用鼠标输入分支。</summary>
    [StructLayout(LayoutKind.Explicit)]
    internal struct InputUnion
    {
        /// <summary>鼠标输入数据，位于联合体起始偏移处。</summary>
        [FieldOffset(0)]
        public MouseInput Mouse;
    }

    /// <summary>输入事件结构，对应 Win32 的 INPUT。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        /// <summary>输入事件类型，鼠标事件为 InputMouse。</summary>
        public uint Type;

        /// <summary>输入事件的具体数据。</summary>
        public InputUnion Data;
    }

    /// <summary>
    /// 向系统发送输入事件。本工具仅发送零位移鼠标移动事件。
    /// </summary>
    /// <param name="numberOfInputs">输入事件数量。</param>
    /// <param name="inputs">输入事件数组。</param>
    /// <param name="structSize">单个输入事件结构的字节大小。</param>
    /// <returns>成功插入的输入事件数量，小于请求数量时表示被部分拦截或失败。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint SendInput(uint numberOfInputs, [In] Input[] inputs, int structSize);

    /// <summary>最后输入信息结构，对应 Win32 的 LASTINPUTINFO。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct LastInputInfo
    {
        /// <summary>结构大小，调用前必须设置为结构体的字节数。</summary>
        public uint Size;

        /// <summary>最后一次输入事件发生的系统刻度计数。</summary>
        public uint Time;
    }

    /// <summary>
    /// 获取最后一次用户输入事件的时间戳，用于观察输入空闲时长。
    /// 注意：纯被动的 SetThreadExecutionState 不会更新该值，只有真实或合成输入才会更新。
    /// </summary>
    /// <param name="info">接收最后输入信息的结构，调用前需设置 Size 字段。</param>
    /// <returns>成功返回 true，失败返回 false。</returns>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetLastInputInfo(ref LastInputInfo info);
}
