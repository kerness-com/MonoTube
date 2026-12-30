using System.Windows;

namespace MonoTube;

internal sealed record AccountViewModel(bool SignedIn)
{
    public string Status => SignedIn ? "Сеанс YouTube сохранён" : "Войдите в аккаунт YouTube";
    public string Action => SignedIn ? "Выйти" : "Войти";
}

public partial class AccountWindow : Window
{
    public AccountWindow()
    {
        InitializeComponent();
        RefreshAccount();
    }

    private void RefreshAccount() => DataContext = new AccountViewModel(SessionStore.Current.Load().Length > 0);

    private async void ChangeAccount(object sender, RoutedEventArgs args)
    {
        try
        {
            if (DataContext is AccountViewModel { SignedIn: true })
            {
                IsEnabled = false;
                await SessionStore.Current.ClearAsync();
            }
            else new LoginWindow { Owner = this }.ShowDialog();
        }
        catch { MessageBox.Show(this, "Не удалось очистить профиль. Повторите выход.", "MonoTube"); }
        finally
        {
            IsEnabled = true;
            RefreshAccount();
        }
    }
}
