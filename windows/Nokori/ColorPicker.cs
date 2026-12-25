using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Nokori;

/// <summary>Windows 標準の「色の設定」画面</summary>
static class ColorPicker
{
    [StructLayout(LayoutKind.Sequential)]
    struct ChooseColorArgs
    {
        public int Size;
        public nint Owner, Instance;
        public int Color; // 0x00BBGGRR
        public nint Custom;
        public int Flags;
        public nint Data, Hook, Template;
    }

    [DllImport("comdlg32.dll", EntryPoint = "ChooseColorW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ChooseColor(ref ChooseColorArgs args);

    // 画面の「作成した色」。アプリを閉じるまで覚えておく
    static readonly int[] custom = [.. Enumerable.Repeat(0xFFFFFF, 16)];

    /// <summary>"#rrggbb" を受け取り、選ばれた色を返す。取り消したら null</summary>
    public static string? Show(Window owner, string color)
    {
        static int Swap(int c) => (c & 0xFF) << 16 | c & 0xFF00 | c >> 16 & 0xFF;
        var pin = GCHandle.Alloc(custom, GCHandleType.Pinned);
        try
        {
            var args = new ChooseColorArgs
            {
                Size = Marshal.SizeOf<ChooseColorArgs>(), Owner = new WindowInteropHelper(owner).Handle,
                Color = Swap(Convert.ToInt32(color[1..], 16)), Custom = pin.AddrOfPinnedObject(), Flags = 0x1 | 0x2, // 初期値を使う、全部の色を開く
            };
            return ChooseColor(ref args) ? $"#{Swap(args.Color):x6}" : null;
        }
        finally { pin.Free(); }
    }
}
