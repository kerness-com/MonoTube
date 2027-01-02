<div align="center">
  <img src="MonoTube%20logo.png" width="128" alt="Логотип MonoTube">
  <h1>MonoTube</h1>
  <p>Неофициальный клиент YouTube для Windows с поиском, подписками и встроенным плеером.</p>
  <p>
    <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-0078D4">
    <img alt="C# и WPF" src="https://img.shields.io/badge/C%23-WPF-512BD4">
    <img alt="Rust" src="https://img.shields.io/badge/Rust-2024-B45309">
    <a href="https://github.com/kerness-com/MonoTube/releases/tag/v1.1.0"><img alt="Версия 1.1.0" src="https://img.shields.io/badge/версия-1.1.0-287D52"></a>
  </p>
</div>

[![Главная страница MonoTube](docs/screenshots/home.png)](docs/screenshots/home.png)

| [![История просмотров в библиотеке](docs/screenshots/library.png)](docs/screenshots/library.png) | [![Статистика в профиле](docs/screenshots/profile.png)](docs/screenshots/profile.png) |
|:---:|:---:|
| Библиотека | Профиль |

На снимках показаны демонстрационная подборка видео и пример статистики.

## Возможности

- Открывайте главную и подписки, ищите ролики по названию.
- Фильтруйте ленту по дате, длительности и отметке о просмотре.
- Находите историю просмотров и плейлисты в библиотеке.
- Управляйте плеером с клавиатуры или через панель мультимедиа Windows.
- Сравнивайте время просмотра по каналам и дням в профиле.
- Выбирайте одну из четырёх тем оформления.

## Установка

Нужны 64-разрядная Windows 10 (версия 2004 или новее) или 11 на процессоре x64, поддержка Direct3D 11, доступ к интернету и [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). Среда .NET 10 входит в ZIP.

1. На [странице релиза](https://github.com/kerness-com/MonoTube/releases/tag/v1.1.0) скачайте **MonoTube-1.1.0-win-x64.zip** из раздела Assets.
2. Распакуйте весь архив в отдельную папку.
3. Запустите `MonoTube.exe` и войдите в аккаунт YouTube, чтобы открыть ленту и библиотеку.

## Горячие клавиши

В таблице приведены стандартные сочетания. Клавиши плеера можно переназначить в настройках. Во время ввода текста клавиши плеера не действуют.

| Клавиши | Действие |
|---|---|
| `Ctrl` + `K` | Перейти к поиску |
| `Enter` | Выполнить поиск из поля ввода |
| `Пробел` или `K` | Пауза или продолжение просмотра |
| `J` / `L` | Назад / вперёд на 10 секунд |
| `←` / `→` | Назад / вперёд на 5 секунд |
| `↑` / `↓` | Увеличить / уменьшить громкость |
| `M` | Выключить или включить звук |
| `,` / `.` | Снизить / повысить скорость на 0,25× |
| `C` | Включить или выключить доступные субтитры |
| `F` | Полноэкранный режим |
| `T` | Широкий режим |
| `I` | Мини-плеер |
| `Alt` + `←` | Вернуться на предыдущую страницу |

## Сборка из исходников

Для сборки версии 1.1.0 используйте [исходники тега v1.1.0](https://github.com/kerness-com/MonoTube/tree/v1.1.0). Ветка `main` содержит более ранний код приложения.

Установите PowerShell 7, .NET 10 SDK, rustup с набором инструментов `stable-x86_64-pc-windows-msvc` и WebView2 Runtime. Для компоновки Rust подойдут Visual Studio Build Tools с C++ и Windows SDK. Если они недоступны, скрипт загружает библиотеки Microsoft и использует `rust-lld`.

Если установлен Git, откройте PowerShell и выполните команды ниже.

```powershell
git clone --branch v1.1.0 --depth 1 https://github.com/kerness-com/MonoTube.git
Set-Location MonoTube
pwsh -File ./build.ps1 -SelfContained
```

Скрипт загружает зависимости, в том числе libmpv, yt-dlp, Python и Deno, сверяет SHA-256 загруженных архивов, запускает тесты Rust и проверяет собранное приложение. Затем скрипт закрывает запущенный MonoTube и устанавливает сборку в `%LOCALAPPDATA%\Programs\MonoTube`. Без параметра `-SelfContained` для запуска понадобится .NET Desktop Runtime 10 x64.

## Ограничения

MonoTube — независимый неофициальный проект. Он не связан с YouTube или Google. Изменения на стороне YouTube могут нарушить вход, загрузку лент или воспроизведение видео.

[Возможности и известные проблемы версии 1.1.0](CHANGELOG.md)
