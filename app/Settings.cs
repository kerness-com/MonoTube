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
        var layout = new DockPanel();
        root.Children.Add(layout);
        var sections = new StackPanel { Width = 220, Margin = Gap(right: 32) };
        var content = new StackPanel { MaxWidth = 640 };
        layout.Children.Add(sections);
        layout.Children.Add(content);
        var groups = new Dictionary<string, Border>();
        StackPanel group = new();
        void Section(string name)
        {
            group = new StackPanel();
            var box = Block("Surface");
            box.Padding = new Thickness(16);
            box.Child = group;
            var heading = Label(name, "H2");
            heading.Margin = Gap(bottom: 16);
            group.Children.Add(heading);
            groups.Add(name, box);
        }
        void Row(string name, FrameworkElement input, string hint = "")
        {
            var row = new DockPanel { MinHeight = 56 };
            if (group.Children.Count > 1) group.Children.Add(Block("BorderBrush", height: 1));
            var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(Label(name, "Caption"));
            if (hint != "")
            {
                var help = Label(hint, "Caption", "TextSecondary");
                help.FontSize = 12;
                label.Children.Add(help);
            }
            input.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(input, Dock.Right);
            row.Children.Add(input);
            row.Children.Add(label);
            group.Children.Add(row);
        }
        Button Toggle(bool enabled, Action<bool> changed)
        {
            var button = ButtonFor("", () => {}, "GhostButton");
            button.Padding = default;
            button.Height = 22;
            var track = Block("SurfaceHover", 40, 22);
            track.CornerRadius = new CornerRadius(11);
            var knob = Block("OnPrimary", 16, 16, true);
            knob.Margin = new Thickness(3,0,3,0);
            track.Child = knob;
            button.Content = track;
            void Paint()
            {
                knob.HorizontalAlignment = enabled ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                knob.SetResourceReference(BackgroundProperty, enabled ? "OnPrimary" : "Text");
                track.SetResourceReference(BackgroundProperty, enabled ? "Primary" : "SurfaceHover");
            }
            button.Click += (_, _) => { changed(enabled = !enabled); Paint(); prefs.Save(); };
            Paint();
            return button;
        }
        Button Choice<T>(T[] values, T value, Func<T, string> display, Action<T> changed)
        {
            var button = ButtonFor(display(value) + "  ▾", () => { }, "PillButton");
            var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            button.Click += (_, _) => menu.IsOpen = true;
            menu.SetResourceReference(BackgroundProperty, "Surface");
            menu.SetResourceReference(ForegroundProperty, "Text");
            foreach (var item in values)
            {
                var option = new MenuItem { Header = display(item), Padding = Gap(12, 8, 12, 8) };
                option.Click += (_, _) => { button.Content = display(item) + "  ▾"; changed(item); prefs.Save(); };
                menu.Items.Add(option);
            }
            return button;
        }
        Section("Внешний вид");
        Row("Тема", Choice(["Dark", "Oled", "Light"], prefs.Theme,
            x => x == "Light" ? "Светлая" : x == "Oled" ? "OLED" : "Тёмная",
            x => { prefs.Theme = x; Theme.Apply(x); }), "Цвет фона приложения");
        Row("Подсветка плеера", Toggle(prefs.Glow, x => prefs.Glow = x), "Мягкий свет цвета кадра");
        Section("Спонсоры");
        Row("Пропускать автоматически", Toggle(prefs.Sponsors, x => prefs.Sponsors = x), "SponsorBlock, затем анализ субтитров");
        Row("Ключ Gemini", ButtonFor("Изменить", EditGeminiKey, "PillButton"), "Хранится в Windows Credential Manager");
        Section("Воспроизведение");
        Row("Качество", Choice([0, 360, 480, 720, 1080, 1440, 2160], prefs.Quality,
            x => x == 0 ? "Авто" : x + "p", x => prefs.Quality = x), "Для новых видео");
        Row("Продолжать с места остановки", Toggle(prefs.ContinuePlayback, x => prefs.ContinuePlayback = x));
        Section("Дополнительно");
        Row("Скорость", Choice([.5, .75, 1, 1.25, 1.5, 1.75, 2], prefs.Speed, x => x + "×", x => prefs.Speed = x));
        Row("Автопродолжение", Toggle(prefs.AutoPlay, x => prefs.AutoPlay = x));
        Section("Цвет");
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
        Section("Горячие клавиши");
        Row("Поиск", Label("Ctrl + K", "Caption"));
        Row("Воспроизведение и пауза", Label("K", "Caption"));
        Row("Назад и вперёд на 10 секунд", Label("J / L", "Caption"));
        Row("Полный экран", Label("F", "Caption"));
        Row("Мини-плеер", Label("I", "Caption"));
        Section("Аккаунт");
        Row("YouTube", ButtonFor("Выйти", SignOut, "PillButton"));
        var update = ButtonFor("Обновить", () => { }, "PillButton");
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
        void SelectSection(string selected, params string[] names)
        {
            foreach (Button button in sections.Children)
            {
                bool active = Equals(button.Content, selected);
                button.SetResourceReference(BackgroundProperty, active ? "Surface2" : "TransparentBrush");
                button.SetResourceReference(ForegroundProperty, active ? "Text" : "TextSecondary");
            }
            content.Children.Clear();
            foreach (var name in names)
            {
                var box = groups[name];
                box.Margin = Gap(top: content.Children.Count == 0 ? 0 : 16);
                content.Children.Add(box);
            }
            Scroller.ScrollToTop();
        }
        foreach (string name in new[] { "Внешний вид", "Воспроизведение", "Спонсоры", "Горячие клавиши", "Аккаунт" })
        {
            var nav = ButtonFor(name, () =>
            {
                if (name == "Внешний вид") SelectSection(name, name, "Спонсоры", "Воспроизведение", "Цвет");
                else if (name == "Воспроизведение") SelectSection(name, name, "Дополнительно");
                else SelectSection(name, name);
            });
            nav.HorizontalContentAlignment = HorizontalAlignment.Left;
            nav.Padding = new Thickness(14, 0, 14, 0);
            nav.FontSize = 14;
            sections.Children.Add(nav);
        }
        SelectSection("Внешний вид", "Внешний вид", "Спонсоры", "Воспроизведение");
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

    partial void CardActions(Video item, FrameworkElement card, Action<string, Action, string?> add);
    partial void HeroActions(Panel buttons, Video item);
    partial void ChannelAction(Panel buttons, string channel, Feed data);
    partial void VideoActions(Panel buttons, Video item, Feed data);
}
