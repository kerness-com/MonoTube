using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    // Existing keys never appear in the UI or preferences.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string TargetName;
        public nint Comment;
        public long LastWritten;
        public uint Size;
        public nint Blob;
        public uint Persist, AttributeCount;
        public nint Attributes, Alias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool WriteKey(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool ReadKey(string target, uint type, uint flags, out nint value);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(nint value);

    internal static string? GeminiKey()
    {
        if (!ReadKey("MonoTube/Gemini", 1, 0, out var handle)) return null;
        try
        {
            var saved = Marshal.PtrToStructure<Credential>(handle);
            return Marshal.PtrToStringUni(saved.Blob, (int)saved.Size / 2);
        }
        finally { CredFree(handle); }
    }

    private void EditGeminiKey()
    {
        var input = new PasswordBox { Padding = new Thickness(10), Margin = Gap(top: 16, bottom: 16),
            MaxLength = 1024, Background = R<System.Windows.Media.Brush>("Surface2"),
            Foreground = R<System.Windows.Media.Brush>("Text"), BorderThickness = default };
        var body = new StackPanel { Margin = new Thickness(24) };
        var dialog = new Window { Owner = this, Title = "Ключ Gemini", Content = body,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = 420, SizeToContent = SizeToContent.Height };
        body.Children.Add(Label("Ключ Gemini", "H2"));
        body.Children.Add(input);
        var status = Label("", "Caption", "Danger");
        body.Children.Add(status);
        var save = ButtonFor("Сохранить", () =>
        {
            using var key = input.SecurePassword;
            if (key.Length == 0) { status.Text = "Введите новый ключ"; return; }
            var entry = new Credential { Type = 1, TargetName = "MonoTube/Gemini", UserName = "MonoTube",
                Persist = 2, Blob = Marshal.SecureStringToGlobalAllocUnicode(key), Size = (uint)key.Length * 2 };
            try
            {
                if (WriteKey(ref entry, 0)) dialog.DialogResult = true;
                else status.Text = "Не удалось сохранить ключ в Windows";
            }
            finally { Marshal.ZeroFreeGlobalAllocUnicode(entry.Blob); }
        }, "ActiveChip");
        var cancel = ButtonFor("Отмена", dialog.Close);
        cancel.IsCancel = true;
        body.Children.Add(Line(save, cancel));
        dialog.Loaded += (_, _) => input.Focus();
        dialog.ShowDialog();
    }
}
