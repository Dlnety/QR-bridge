# Сборка QR-моста 1.5.0

Распакуйте архив исходников и откройте папку `QR-Most` в VS Code или файл `QR-Most.slnx` в Visual Studio 2026. Команды ниже запускаются из папки, где лежит `QR-Most.slnx`. Для сборки установите [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).

## Как изменить код и проверить изменения

- `src/QrMost.App/MainView.axaml` задаёт главный экран. Стили находятся в `src/QrMost.App/App.axaml`, а анимация устройств в `src/QrMost.App/DeviceScene.cs`.
- `src/QrMost.Core` содержит подключение, передачу файлов и историю.
- `src/QrMost.Desktop`, `src/QrMost.Android` и `src/QrMost.iOS` содержат запуск приложения и код для соответствующих платформ.

```sh
dotnet --version
dotnet run --project src/QrMost.Desktop
dotnet test QR-Most.slnx
```

## Linux x64

```bash
dotnet publish src/QrMost.Desktop -c Release -r linux-x64 --self-contained true -o artifacts/linux-x64
./artifacts/linux-x64/QrMost.Desktop
tar -C artifacts -czf artifacts/QR-Most-Linux-x64.tar.gz linux-x64
```

Папка `artifacts/linux-x64` содержит приложение и его библиотеки. Для запуска используется графическая сессия X11 или Wayland с XWayland. В Debian и Ubuntu при отсутствии системных библиотек установите их командой `sudo apt install libx11-6 libice6 libsm6 libfontconfig1`. [Руководство Avalonia по Linux](https://docs.avaloniaui.net/docs/platform-specific-guides/linux)

## Windows x64

```powershell
dotnet publish src/QrMost.Desktop -c Release -r win-x64 --self-contained true -o artifacts/win-x64
.\artifacts\win-x64\QrMost.Desktop.exe
Compress-Archive -Path artifacts/win-x64 -DestinationPath artifacts/QR-Most-Windows-x64.zip -Force
```

Для переноса на другой компьютер скопируйте или заархивируйте папку `artifacts/win-x64` целиком. Сборки Windows, Linux и macOS, сделанные этими командами, уже включают среду выполнения .NET. [Команда dotnet publish](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-publish)

### Установщик Windows

После публикации в `artifacts/win-x64` запустите компилятор Inno Setup. Если Inno Setup установлен в другую папку, замените путь к `ISCC.exe`. [Скачать Inno Setup 6](https://jrsoftware.org/inno-setup/downloads)

```powershell
& 'C:/Program Files (x86)/Inno Setup 6/ISCC.exe' 'packaging/windows/QR-Most.iss'
```

Файл `QR-Most-Windows-x64-Setup-1.5.0.exe` появится в папке `artifacts`. Установщик размещает приложение в папке текущего пользователя, добавляет ярлык в меню «Пуск» и пункт удаления в настройках Windows. При удалении сохраняются файлы, настройки и история пользователя.

## macOS

На Mac с M-серией используйте `osx-arm64`, на Mac с процессором Intel — `osx-x64`. Следующие команды в Terminal создают `QR-Most.app` и ZIP-архив. Измените первую строку для Intel. [Список идентификаторов .NET](https://learn.microsoft.com/en-us/dotnet/core/rid-catalog)

```bash
RID=osx-arm64
dotnet publish src/QrMost.Desktop -c Release -r "$RID" --self-contained true -o "artifacts/$RID"

APP="$(mktemp -d "$PWD/artifacts/macos.XXXXXX")/QR-Most.app"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp -R "artifacts/$RID/." "$APP/Contents/MacOS/"
mv "$APP/Contents/MacOS/QrMost.Desktop" "$APP/Contents/MacOS/QR-Most"
chmod +x "$APP/Contents/MacOS/QR-Most"
cp src/QrMost.Desktop/macOS/Info.plist "$APP/Contents/Info.plist"
cp src/QrMost.Desktop/macOS/QR-Most.icns "$APP/Contents/Resources/"

find "$APP/Contents/MacOS" -type f \( -name '*.dylib' -o -name createdump \) -exec codesign --force --sign - {} \;
codesign --force --sign - "$APP"
codesign --verify --deep --strict "$APP"
ditto -c -k --keepParent "$APP" "artifacts/QR-Most-$RID.zip"
```

Команда `codesign --sign -` создаёт локальную подпись. Для распространения с обычным прохождением Gatekeeper используется подпись Developer ID и нотариализация. [Подпись macOS](https://developer.apple.com/documentation/xcode/creating-distribution-signed-code-for-the-mac/) · [Нотариализация](https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution)

## Android ARM64

Пример для PowerShell на Windows. Установите рабочую нагрузку Android. Если Android SDK с API 36 и JDK 21 уже установлены, укажите их пути в первых двух строках. Для чистой установки укажите папки и выполните последнюю команду, если принимаете условия Android SDK. [Установка зависимостей .NET for Android](https://learn.microsoft.com/en-us/dotnet/android/getting-started/installation/dependencies)

```powershell
$androidSdk = Join-Path $env:LOCALAPPDATA 'Android\Sdk'
$jdk = Join-Path $env:LOCALAPPDATA 'QR-Most\jdk'
dotnet workload install android
dotnet build src/QrMost.Android -t:InstallAndroidDependencies -f net10.0-android36.0 "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$jdk" -p:AcceptAndroidSDKLicenses=True
```

В том же PowerShell соберите APK. Идентификатор `org.qrmost.localbuild` позволяет поставить эту сборку рядом с готовым QR-мостом.

```powershell
dotnet publish src/QrMost.Android -f net10.0-android36.0 -c Release -p:RuntimeIdentifier=android-arm64 -p:ApplicationId=org.qrmost.localbuild -p:AndroidPackageFormats=apk -p:RunAOTCompilation=false "-p:AndroidSdkDirectory=$androidSdk" "-p:JavaSdkDirectory=$jdk" -o artifacts/android
Get-ChildItem artifacts/android -Filter '*-Signed.apk'
```

Для установки используйте `artifacts/android/org.qrmost.localbuild-Signed.apk`. Эта команда использует отладочный ключ .NET для Android. Для собственных релизов можно создать постоянный ключ и задать его при сборке. Android требует ту же подпись при обновлении приложения с тем же идентификатором. [Подпись APK](https://learn.microsoft.com/en-us/dotnet/maui/android/deployment/publish-cli?view=net-maui-10.0)

## iPhone

Для сборки нужен Mac с Xcode, совместимым с установленной рабочей нагрузкой .NET iOS. Откройте Xcode, войдите в свою учётную запись Apple и подготовьте сертификат разработки и профиль для нужного iPhone. Идентификатор приложения в команде должен совпадать с профилем. Для личного тестирования на своём устройстве Apple поддерживает подпись через Personal Team в Xcode. [Тестирование на своём устройстве](https://developer.apple.com/help/account/basics/about-your-developer-account) · [Подготовка физического iPhone](https://developer.apple.com/documentation/xcode/distributing-apps-to-your-development-devices)

```bash
dotnet workload install ios
security find-identity -v -p codesigning
mkdir -p artifacts/ios

dotnet build src/QrMost.iOS -f net10.0-ios -c Release \
  -p:RuntimeIdentifier=ios-arm64 \
  -p:BuildIpa=true \
  -p:ApplicationId=org.example.qrmost \
  -p:CodesignKey="Apple Development: Имя владельца сертификата (TEAMID)" \
  -p:CodesignProvision="Имя или UUID профиля подписи" \
  -p:IpaPackagePath="$PWD/artifacts/ios/QR-Most.ipa"
```

Подставьте идентификатор приложения, ключ и профиль подписи. После успешной сборки файл появится в `artifacts/ios/QR-Most.ipa`. Собранный с профилем разработки пакет подходит для устройств, включённых в этот профиль. [Параметры сборки .NET iOS](https://learn.microsoft.com/en-us/dotnet/ios/building-apps/build-properties)

Для симулятора на Apple Silicon используйте команду ниже. Для Intel замените идентификатор на `iossimulator-x64`.

```bash
dotnet build src/QrMost.iOS -f net10.0-ios -c Debug -p:RuntimeIdentifier=iossimulator-arm64
```
