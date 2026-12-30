# MonoTube

Нативное приложение для Windows x64. Интерфейс на WPF (.NET 10), ядро на Rust через C ABI.

## Сборка

Нужны PowerShell 7, .NET 10 SDK, rustup, WebView2 Runtime и Visual Studio Build Tools.
В корне проекта запустите `pwsh -File ./build.ps1`. Для включения среды .NET добавьте `-SelfContained`.
Скрипт скачивает закреплённые версии libmpv, yt-dlp, Deno и 7zr в .tools, сверяет SHA-256.
Если нет C++ или Windows SDK, используются локальные библиотеки Microsoft и rust-lld.
Rust выбирает MSVC только для этого каталога.

После публикации скрипт проверяет загрузку ядра Rust, libmpv и наличие WebView2.
Исполняемый файл — `out/MonoTube.exe`. Ключ `--self-test` также проверяет DPAPI, фильтрацию данных и удаление временного тестового профиля.

## Сеанс

Нажмите «Войти» и авторизуйтесь на YouTube в отдельном окне. При отказе Google закройте окно.
Обычные браузеры не используются. После входа WebView2 закрывается. Сеанс хранится в
`%LOCALAPPDATA%\MonoTube-v2\session.dpapi` и защищён DPAPI текущего пользователя.
«Выйти» удаляет локальный сеанс и профиль MonoTube.
