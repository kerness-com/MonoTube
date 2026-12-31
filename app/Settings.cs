using System.Windows;
using System.Windows.Controls;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    private void Settings()
    {
        var root = Body();
        root.MaxWidth = 892;
        root.Children.Add(Label("Настройки", "H1"));
        var layout = new DockPanel { Margin = Gap(top: 24) };
        root.Children.Add(layout);
        var sections = new StackPanel { Width = 220, Margin = Gap(right: 32) };
        var content = new StackPanel { MaxWidth = 640 };
        layout.Children.Add(sections);
        layout.Children.Add(content);
        StackPanel group = new();
        void Section(string name)
        {
            group = new StackPanel();
            var box = Block("Surface");
            box.Padding = Gap(16,8,16,8);
            box.Child = group;
            box.Margin = Gap(top: 12, bottom: 24);
            var title = Label(name, "H2");
            title.FontSize = 20;
            content.Children.Add(title);
            content.Children.Add(box);
            var nav = ButtonFor(name, () => Scroller.ScrollToVerticalOffset(
                title.TranslatePoint(default, Page).Y - 16));
            nav.HorizontalContentAlignment = HorizontalAlignment.Left;
            nav.Margin = Gap(bottom: 4);
            sections.Children.Add(nav);
        }
        void Row(string name, FrameworkElement input)
        {
            var row = new Grid { Height = 52 };
            string hint = name switch
            {
                "Тема" => "Цвет фона и текста",
                "Акцент" => "Выделение и прогресс просмотра",
                "Качество" => "Максимальное разрешение видео",
                "Скорость" => "Темп воспроизведения новых роликов",
                "Автопродолжение" => "Открывать следующий ролик",
                "Подсветка" => "Цвет обложки вокруг плеера",
                "YouTube" => "Завершить сеанс на этом устройстве",
                _ => "Проверить наличие новой версии"
            };
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(Label(name));
            var help = Label(hint, "Caption", "TextSecondary");
            help.FontSize = 13;
            label.Children.Add(help);
            input.HorizontalAlignment = HorizontalAlignment.Right;
            input.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);
            row.Children.Add(input);
            group.Children.Add(row);
        }
        Button Toggle(bool enabled, Action<bool> changed)
        {
            var button = ButtonFor("", () => {}, "GhostButton");
            button.Padding = default;
            button.Height = 28;
            var track = Block("Secondary", 44, 26);
            track.CornerRadius = new CornerRadius(13);
            var knob = Block("Text", 18, 18, true);
            knob.Margin = Gap(4,0,4);
            track.Child = knob;
            button.Content = track;
            void Paint()
            {
                knob.HorizontalAlignment = enabled ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                knob.SetResourceReference(BackgroundProperty, enabled ? "OnPrimary" : "Text");
                track.SetResourceReference(BackgroundProperty, enabled ? "Primary" : "Secondary");
            }
            button.Click += (_, _) => { changed(enabled = !enabled); Paint(); prefs.Save(); };
            Paint();
            return button;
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
            var choice = ButtonFor("", () =>
            {
                prefs.Accent = hex;
                Theme.Accent(hex);
                foreach (Button swatch in colors.Children)
                    ((System.Windows.Shapes.Ellipse)swatch.Content).StrokeThickness = (string)swatch.Tag == hex ? 3 : 0;
                prefs.Save();
            }, "IconButton");
            choice.Tag = hex;
            choice.Content = new System.Windows.Shapes.Ellipse { Width = 26, Height = 26,
                Fill = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(hex)!,
                StrokeThickness = prefs.Accent == hex ? 3 : 0, Stroke = System.Windows.Media.Brushes.Gray };
            colors.Children.Add(choice);
        }
        Row("Акцент", colors);
        Row("Подсветка", Toggle(prefs.Glow, x => prefs.Glow = x));
        Section("Воспроизведение");
        Row("Качество", Choice([0, 360, 480, 720, 1080, 1440, 2160], prefs.Quality,
            x => x == 0 ? "Авто" : x + "p", x => prefs.Quality = x));
        Row("Скорость", Choice([.5, .75, 1, 1.25, 1.5, 1.75, 2], prefs.Speed, x => x + "×", x => prefs.Speed = x));
        Row("Автопродолжение", Toggle(prefs.AutoPlay, x => prefs.AutoPlay = x));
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
            prefs.Hidden.Clear();
            prefs.Stats = new();
            queue.Clear();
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
