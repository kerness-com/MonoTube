using System.Windows;
using System.Windows.Controls;
using static MonoTube.Elements;

namespace MonoTube;

public partial class AccountWindow
{
    private void Comments(StackPanel parent, string id, string continuation, CancellationToken token)
    {
        var block = new StackPanel { MaxWidth = 820, Margin = Gap(top: 32), HorizontalAlignment = HorizontalAlignment.Left };
        block.SetBinding(WidthProperty, new System.Windows.Data.Binding("ActualWidth") { Source = parent });
        parent.Children.Add(block);
        var separator = Block("BorderBrush", height: 1);
        separator.Margin = Gap(bottom: 20);
        block.Children.Add(separator);
        string initial = continuation, create = "", newest = "", popular = "";
        var title = Label("Комментарии", "H2");
        var sort = ButtonFor("Популярные  ▾", () => {}, "GhostButton");
        sort.Margin = Gap(left: 12);
        block.Children.Add(Line(title, sort));

        FrameworkElement Composer(string kind, Func<string> action)
        {
            var row = new DockPanel { Margin = Gap(top: kind == "writeComment" ? 12 : 8) };
            if (kind == "replyComment")
            {
                row.MaxWidth = 540;
                row.HorizontalAlignment = HorizontalAlignment.Left;
                row.SetBinding(WidthProperty, new System.Windows.Data.Binding("ActualWidth")
                    { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(StackPanel), 1) });
            }
            var input = new TextBox { Height = 40, MaxLength = 10000 };
            input.MaxWidth = kind == "replyComment" ? 420 : double.PositiveInfinity;
            input.SetResourceReference(BackgroundProperty, "Surface");
            var send = ButtonFor(kind == "writeComment" ? "Отправить" : "Ответить", () => {}, "PillButton");
            System.Windows.Automation.AutomationProperties.SetName(input, kind == "writeComment" ? "Комментарий" : "Ответ");
            send.Margin = Gap(left: 12);
            DockPanel.SetDock(send, Dock.Right);
            row.Children.Add(send);
            row.Children.Add(input);
            send.Click += async (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(input.Text)) { Notify("Введите текст"); return; }
                string key = action();
                if (string.IsNullOrEmpty(key)) { Notify("YouTube не разрешил отправку"); return; }
                send.IsEnabled = input.IsEnabled = false;
                try
                {
                    await Catalog.Request(new { kind, action = key, content = input.Text }, token);
                    input.Clear();
                    Notify(kind == "writeComment" ? "Комментарий отправлен" : "Ответ отправлен");
                }
                catch { if (!token.IsCancellationRequested) Notify("YouTube не подтвердил отправку"); }
                finally { send.IsEnabled = input.IsEnabled = true; }
            };
            return row;
        }

        block.Children.Add(Composer("writeComment", () => create));
        var list = new StackPanel();
        block.Children.Add(list);
        var more = ButtonFor("Ещё", () => {}, "PillButton");
        more.HorizontalAlignment = HorizontalAlignment.Left;
        more.Margin = Gap(top: 16);
        block.Children.Add(more);

        void Add(Panel target, Comment entry)
        {
            var row = new DockPanel { Margin = Gap(top: target == list ? 24 : 12) };
            var avatar = Block("Surface2", 36, 36, true);
            avatar.VerticalAlignment = VerticalAlignment.Top;
            avatar.Margin = Gap(right: 12);
            Pictures.Fill(avatar, entry.Avatar, 72, token, entry.Author);
            row.Children.Add(avatar);
            var text = new StackPanel();
            row.Children.Add(text);
            target.Children.Add(row);
            var author = EmojiLabel(entry.Author, "Caption");
            author.FontWeight = FontWeights.SemiBold;
            var date = Label(entry.Date, "Caption", "TextSecondary");
            author.FontSize = date.FontSize = 13;
            date.Margin = Gap(left: 8);
            text.Children.Add(Line(author, date));
            var message = EmojiLabel(entry.Body, "Caption");
            message.LineHeight = 20;
            message.TextWrapping = TextWrapping.Wrap;
            message.MaxHeight = 80;
            message.MouseLeftButtonUp += (_, _) => message.MaxHeight = message.MaxHeight == 80 ? double.PositiveInfinity : 80;
            text.Children.Add(message);
            var like = ButtonFor(entry.Likes, () => {}, "GhostButton", "thumb_like");
            like.Click += async (_, _) =>
            {
                if (string.IsNullOrEmpty(entry.LikeToken)) { Notify("Лайк недоступен"); return; }
                like.IsEnabled = false;
                try
                {
                    await Catalog.Request(new { kind = "likeComment", action = entry.LikeToken }, token);
                    like.SetResourceReference(BackgroundProperty, "Text");
                    like.SetResourceReference(ForegroundProperty, "Bg");
                    Theme.Like(like);
                    Notify("Лайк поставлен");
                }
                catch
                {
                    like.IsEnabled = true;
                    if (!token.IsCancellationRequested) Notify("Не удалось поставить лайк");
                }
            };
            var reply = ButtonFor("Ответить", () => {}, "GhostButton");
            reply.IsEnabled = !string.IsNullOrEmpty(entry.ReplyToken);
            like.IsEnabled = !string.IsNullOrEmpty(entry.LikeToken);
            var actions = Line(like, reply);
            actions.Margin = new Thickness(0, 6, 0, 0);
            like.FontSize = reply.FontSize = 13;
            text.Children.Add(actions);
            FrameworkElement? editor = null;
            reply.Click += (_, _) =>
            {
                if (editor == null)
                {
                    editor = Composer("replyComment", () => entry.ReplyToken);
                    text.Children.Insert(3, editor);
                }
                else editor.Visibility = editor.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            };
            if (string.IsNullOrEmpty(entry.Thread)) return;
            var nested = new StackPanel();
            text.Children.Add(nested);
            var replies = ButtonFor("Ответы · " + entry.Replies, () => {}, "GhostButton");
            actions.Children.Add(replies);
            string cursor = entry.Thread;
            replies.Click += async (_, _) =>
            {
                if (cursor == "")
                {
                    nested.Visibility = nested.IsVisible ? Visibility.Collapsed : Visibility.Visible;
                    replies.Content = nested.Visibility == Visibility.Visible ? "Скрыть ответы" : "Показать ответы";
                    return;
                }
                replies.IsEnabled = false;
                try
                {
                    var page = await Catalog.Get("comments", id, cursor, token);
                    foreach (var child in page.Entries) Add(nested, child);
                    cursor = page.Continuation == cursor ? "" : page.Continuation;
                    replies.Content = cursor == "" ? "Скрыть ответы" : "Ещё ответы";
                }
                catch { if (!token.IsCancellationRequested) Notify("Не удалось открыть ответы"); }
                finally { replies.IsEnabled = true; }
            };
        }

        async Task Load(string cursor, string? order = null)
        {
            sort.IsEnabled = more.IsEnabled = false;
            try
            {
                var data = await Catalog.Get("comments", id, cursor, token);
                if (token.IsCancellationRequested) return;
                if (order != null)
                {
                    sort.Content = order + "  ▾";
                    list.Children.Clear();
                }
                if (data.CreateToken != "") create = data.CreateToken;
                if (data.Newest != "") newest = data.Newest;
                if (data.Popular != "") popular = data.Popular;
                foreach (var entry in data.Entries) Add(list, entry);
                title.Text = $"Комментарии · {list.Children.Count}";
                continuation = cursor == data.Continuation ? "" : data.Continuation;
                more.Visibility = continuation == "" ? Visibility.Collapsed : Visibility.Visible;
            }
            catch { if (!token.IsCancellationRequested) Notify("Не удалось загрузить комментарии"); }
            finally { more.IsEnabled = sort.IsEnabled = true; }
        }
        sort.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = sort };
            foreach (var (label, key) in new[] { ("Популярные", popular == "" ? initial : popular), ("Сначала новые", newest) })
            {
                var item = new MenuItem { Header = label };
                item.Click += async (_, _) =>
                {
                    if (key == "") Notify("Сортировка недоступна");
                    else await Load(key, label);
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        };
        more.Click += async (_, _) => await Load(continuation);
        _ = Load(initial);
    }
}
