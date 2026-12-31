using System.Windows;
using System.Windows.Controls;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    private void Settings()
    {
        var body = Body();
        body.MaxWidth = D("SettingsWidth");
        body.Children.Add(Label("Настройки", "H1"));
        void Section(string name)
        {
            var header = Label(name, "H2");
            header.Margin = Gap(top: 32, bottom: 8);
            body.Children.Add(header);
        }
        void Row(string name, FrameworkElement input)
        {
            var row = new Grid { Height = D("SettingHeight") };
            var label = Label(name);
            label.VerticalAlignment = VerticalAlignment.Center;
            input.HorizontalAlignment = HorizontalAlignment.Right;
            input.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            row.Children.Add(input);
            body.Children.Add(row);
        }
        Button Choice<T>(T[] values, T value, Func<T, string> display, Action<T> changed)
        {
            var button = ButtonFor(display(value), () => { }, "SecondaryButton");
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            button.Click += (_, _) => menu.IsOpen = true;
            menu.SetResourceReference(BackgroundProperty, "Surface");
            menu.SetResourceReference(ForegroundProperty, "Text");
            foreach (var item in values)
            {
                var option = new MenuItem { Header = display(item), Padding = Gap(12, 8, 12, 8) };
                option.Click += (_, _) => { button.Content = display(item); changed(item); prefs.Save(); };
                menu.Items.Add(option);
            }
            return button;
        }
        Section("Внешний вид");
        Row("Тема", Choice(["Dark", "Oled", "Light"], prefs.Theme,
            x => x == "Light" ? "Светлая" : x == "Oled" ? "OLED" : "Тёмная",
            x => { prefs.Theme = x; Theme.Apply(x); }));
        var colors = Line();
        foreach (string hex in Theme.Accents)
        {
            var choice = ButtonFor("", () => { prefs.Accent = hex; Theme.Accent(hex); prefs.Save(); }, "IconButton");
            choice.Content = new System.Windows.Shapes.Ellipse { Width = 26, Height = 26,
                Fill = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(hex)!,
                Stroke = System.Windows.Media.Brushes.Gray };
            colors.Children.Add(choice);
        }
        Row("Акцент", colors);
        Section("Воспроизведение");
        Row("Качество", Choice([0, 360, 480, 720, 1080, 1440, 2160], prefs.Quality,
            x => x == 0 ? "Авто" : x + "p", x => prefs.Quality = x));
        Row("Скорость", Choice([.5, .75, 1, 1.25, 1.5, 1.75, 2], prefs.Speed, x => x + "×", x => prefs.Speed = x));
        Row("Автопродолжение", Choice([true, false], prefs.AutoPlay, x => x ? "Вкл" : "Выкл", x => prefs.AutoPlay = x));
        SponsorSettings(Section, Row);
        Section("Аккаунт");
        Row("YouTube", ButtonFor("Выйти", SignOut, "SecondaryButton"));
        Section("Обновления");
        var update = ButtonFor("Обновить", () => { }, "SecondaryButton");
        update.Click += async (_, _) =>
        {
            update.IsEnabled = false;
            try
            {
                var info = new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(AppContext.BaseDirectory, "yt-dlp", "yt-dlp.exe"))
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                    RedirectStandardOutput = true, WorkingDirectory = AppContext.BaseDirectory,
                    Arguments = "--ignore-config --no-plugin-dirs --socket-timeout 15 --update"
                };
                using var process = System.Diagnostics.Process.Start(info)!;
                await Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(System.IO.Stream.Null),
                    process.StandardError.BaseStream.CopyToAsync(System.IO.Stream.Null), process.WaitForExitAsync());
                Notify(process.ExitCode == 0 ? "Проверка yt-dlp завершена" : "Не удалось обновить yt-dlp.");
            }
            catch { Notify("Не удалось запустить обновление."); }
            finally { update.IsEnabled = true; }
        };
        Row("yt-dlp", update);
    }

    private async void SignOut()
    {
        IsEnabled = false;
        try
        {
            StopPlayer();
            PlayerResolver.Clear();
            prefs.Resume.Clear();
            prefs.Searches = [];
            prefs.Save();
            knownTitles.Clear();
            Query.Clear();
            Pictures.Clear();
            Avatar.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextMuted");
            await SessionStore.Current.ClearAsync();
        }
        catch { Notify("Не удалось полностью очистить профиль."); }
        finally
        {
            IsEnabled = true;
            RefreshAccount();
        }
    }

    partial void SponsorSettings(Action<string> section, Action<string, FrameworkElement> row);
    partial void CardActions(Video item, FrameworkElement card, Action<string, Action, string?> add);
    partial void HeroActions(Panel buttons, Video item);
    partial void ChannelAction(Panel buttons, string channel, Feed data);
    partial void VideoActions(Panel buttons, Video item, Feed data);
}
