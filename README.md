# QR-мост

**Передавайте файлы, фото и ссылки между устройствами в одной локальной сети.**

Покажите QR-код на одном устройстве и отсканируйте его на другом. После подключения отправлять и принимать можно с любой стороны.

**[Скачать QR-мост][latest]** · [Как пользоваться](#как-пользоваться) · [Собрать из исходников](BUILD.md)

![Ноутбук и телефон держатся за руки после подключения в QR-мосте](docs/qr-most.png)

## Скачать

| Система | Версия 1.2.1 | Как запустить |
| --- | --- | --- |
| Windows x64 | [ZIP][windows] | Распакуйте архив целиком и запустите `QR-Most.exe`. |
| Linux x64 | [TAR.GZ][linux] | Распакуйте архив и запустите `./QR-Most` из папки приложения. [Системные зависимости](BUILD.md#linux-x64) |
| macOS | [Apple Silicon][mac-arm] · [Intel][mac-intel] | Распакуйте архив и откройте `QR-Most.app`. |
| Android ARM64 | [APK][android] | Откройте скачанный APK на устройстве для установки. |
| iPhone | [Команды сборки](BUILD.md#iphone) | Исходники доступны. Для установки нужна сборка с Xcode и профиль подписи. |

У сборок macOS локальная подпись. Gatekeeper может заблокировать первый запуск. [О подписи и нотариализации](BUILD.md#macos)

## Как пользоваться

1. Подключите оба устройства к одной локальной сети и откройте QR-мост.
2. На первом нажмите **Показать QR**, на втором — **Сканировать камерой**. Можно также открыть изображение QR или вставить код приглашения. Приглашение действует три минуты.
3. Выберите файл, фото или ссылку. На компьютере файл можно перетащить в область **Перетащите файл сюда**.
4. Получатель увидит название файла и размер и сможет нажать **Принять**. Во время отправки видно прогресс, а по рукам устройств движется конверт.

История открывается по значку часов справа внизу. На компьютере папку приёма можно изменить в настройках. На телефоне сохраните файл в нужное место через **Сохранить копию** в истории. Чтобы разорвать связь, дважды нажмите на соединённые руки или выберите **Отключиться**.

Передача идёт напрямую по локальной сети с шифрованием TLS. Сканер принимает приглашения в формате QR-моста.

## Разработка

Проект написан на C# и .NET 10. Интерфейс на Avalonia, логика подключения и передачи в отдельной библиотеке.

```sh
dotnet run --project src/QrMost.Desktop
dotnet test QR-Most.slnx
```

[Команды сборки для всех платформ](BUILD.md) · [Сценарий демонстрации](DEMO.md) · [Сообщить об ошибке][issues]

<details>
<summary>Структура проекта, CLI и горячие клавиши</summary>

| Проект | Что внутри |
| --- | --- |
| `QrMost.Core` | Приглашения, соединение, передача и история. |
| `QrMost.App` | Общий интерфейс и анимация устройств. |
| `QrMost.Desktop`, `QrMost.Android`, `QrMost.iOS` | Запуск на конкретной платформе и доступ к камере. |
| `QrMost.Cli`, `QrMost.Tests` | Командная строка и автоматические тесты. |

```sh
dotnet run --project src/QrMost.Cli -- --help
dotnet run --project src/QrMost.Cli -- host --folder ./received
dotnet run --project src/QrMost.Cli -- join "КОД_ПРИГЛАШЕНИЯ" --file ./photo.jpg
dotnet run --project src/QrMost.Cli -- join "КОД_ПРИГЛАШЕНИЯ" --link https://example.com
dotnet run --project src/QrMost.Cli -- history ./qr-most-state.json
```

Для демонстрации на одном компьютере используйте [блокнот Jupyter](demo/QR-Most.ipynb).

**F1** открывает справку. **Ctrl+O** или **⌘O** выбирает файл, **Ctrl+L** или **⌘L** открывает отправку ссылки, **Esc** закрывает текущую панель. В меню **···** окна истории можно сохранить или загрузить настройки и историю в JSON.

</details>

Шрифт Onest используется по лицензии [SIL Open Font License](src/QrMost.App/Assets/Fonts/Onest-OFL.txt).

<!-- Перед публикацией замените YOUR-LOGIN/QR-Most на адрес своего репозитория в формате логин/репозиторий. -->
[latest]: https://github.com/YOUR-LOGIN/QR-Most/releases/latest
[windows]: https://github.com/YOUR-LOGIN/QR-Most/releases/download/v1.2.1/QR-Most-Windows-x64-1.2.1.zip
[linux]: https://github.com/YOUR-LOGIN/QR-Most/releases/download/v1.2.1/QR-Most-Linux-x64-1.2.1.tar.gz
[mac-arm]: https://github.com/YOUR-LOGIN/QR-Most/releases/download/v1.2.1/QR-Most-macOS-Apple-Silicon-1.2.1.zip
[mac-intel]: https://github.com/YOUR-LOGIN/QR-Most/releases/download/v1.2.1/QR-Most-macOS-Intel-1.2.1.zip
[android]: https://github.com/YOUR-LOGIN/QR-Most/releases/download/v1.2.1/QR-Most-Android-ARM64-1.2.1.apk
[issues]: https://github.com/YOUR-LOGIN/QR-Most/issues
