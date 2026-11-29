# macos controls

[English](#english)

Портативная утилита для Windows 10 и 11. Сочетание **Alt+Q** запрашивает штатное закрытие всех окон процесса активной программы. Программа может показать диалог сохранения или остаться в трее, если закрытие окон у неё настроено таким образом.

[Скачать macos controls.exe](https://github.com/ttethh-pixel/macos-controls/releases/latest/download/macos-controls.exe) и запустить. Через значок программы в трее можно приостановить Alt+Q или выйти из утилиты. Если Alt+Q уже переназначено в PowerToys или AutoHotkey, освободи сочетание перед запуском.

## Жесты колёсиком

Зажми колёсико, проведи мышью в нужную сторону и отпусти. Порог жеста — 56 пикселей.

| Движение | Действие |
| --- | --- |
| Влево | Перейти на рабочий стол справа |
| Вправо | Перейти на рабочий стол слева |
| Вверх | Открыть «Представление задач». Повтори жест, чтобы вернуться к активному окну |
| Вниз | Показать рабочий стол. Повтори жест, чтобы восстановить окна. В «Представлении задач» жест возвращает к предыдущему окну |

Щёлкни правой кнопкой по значку в трее, чтобы отдельно отключить Alt+Q, жест вверх, жест вниз или переключение столов влево и вправо. Галочка означает, что действие отключено.
В пункте «Мини-справка» можно посмотреть сочетание клавиш и жесты.

В меню трея открой «Настройки…», нажми «Записать», зажми нужные клавиши и/или кнопки мыши одновременно, затем отпусти и сохрани. Для выполнения жеста удерживай назначенное сочетание и двигай мышью. Поддерживаются клавиши клавиатуры, левая и правая кнопки мыши, колёсико и две стандартные боковые кнопки. По умолчанию используется колёсико. Выбор сохраняется между запусками, включая настройки из предыдущей версии.

## Рабочий стол для новых окон

Нажми **Alt+ПКМ** на значке запущенного приложения на панели задач. Можно сначала нажать ПКМ, затем зажать Alt и отпустить ПКМ. В меню выбери рабочий стол по имени или «Без привязки». Если приложение по значку не удалось определить, откроется список запущенных приложений.

Открой приложение, щёлкни правой кнопкой по значку macos controls в трее и выбери «Приложения и рабочие столы…». Выбери приложение и стол, затем нажми «Сохранить». Чтобы удалить правило, выбери «Текущий стол при запуске (без правила)».

Утилита переносит новое окно при первом показе и оставляет активный стол на месте. Окно может на мгновение появиться на исходном столе. Существующие окна можно перемещать вручную. Правила сохраняются между запусками, а после удаления назначенного стола можно выбрать другой. Функция зависит от версии Windows и проверена на Windows 11, сборка 26300.9974.

## Автозапуск при входе в Windows

1. Сохрани `macos controls.exe` в папке, где он будет храниться постоянно.
2. Нажми **Win+R**, введи `shell:startup` и нажми **Enter**. Откроется папка автозагрузки текущего пользователя.
3. В открывшейся папке создай ярлык на `macos controls.exe` через **ПКМ → Создать → Ярлык**.

При следующем входе в Windows утилита запустится автоматически. Чтобы отключить автозапуск, удали ярлык из этой папки. [Инструкция Microsoft](https://support.microsoft.com/en-gb/windows/experience/startup-boot/configure-startup-applications-in-windows)

## Сборка из исходников

Из папки репозитория в PowerShell на 64-битной Windows:

```powershell
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = Join-Path (Split-Path $csc) 'WPF'
& $csc /nologo /optimize+ /codepage:65001 /target:winexe '/out:macos controls.exe' /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/lib:$wpf" /reference:UIAutomationClient.dll /reference:UIAutomationTypes.dll /reference:WindowsBase.dll /win32icon:MacosControls.ico /resource:MacosControls.ico,MacosControls.ico MacosControls.cs DesktopBridge.cs DesktopRules.cs TaskbarDesktopMenu.cs
```

## English

**macos controls** is a portable utility for Windows 10 and 11 that brings macOS-style app closing and virtual desktop gestures to Windows. [Download and run macos controls.exe](https://github.com/ttethh-pixel/macos-controls/releases/latest/download/macos-controls.exe).

Press **Alt+Q** to request a normal close for all windows owned by the active app’s process. Apps can still prompt you to save changes or keep running in the system tray. If PowerToys or AutoHotkey already uses Alt+Q, remove the conflicting binding before launching the utility.

### Mouse gestures

Hold down the mouse wheel (middle button), move the mouse at least 56 pixels horizontally or vertically, and release the button.

| Move | Action |
| --- | --- |
| Left | Switch to the desktop on the right |
| Right | Switch to the desktop on the left |
| Up | Open Task View. Repeat to return to the active window |
| Down | Show the desktop. Repeat to restore the windows. In Task View, return to the previous window |

Right-click the tray icon to disable Alt+Q, the upward gesture, the downward gesture, or horizontal desktop switching independently. A checkmark means the action is disabled.
The «Мини-справка» (Quick help) submenu lists the controls.

Open «Настройки…» (Settings) from the tray menu, click «Записать» (Record), hold your chosen keys and/or mouse buttons together, then release and save. Hold the assigned combination while moving the mouse to perform a gesture. Keyboard keys, left and right mouse buttons, the middle button, and two standard side buttons are supported. The default is the middle mouse button. Your selection persists across restarts, including bindings saved by the previous version.

### Default desktop for new windows

Alt-right-click a running app's taskbar icon, then choose a desktop by name or select «Без привязки» (No assignment). You can also press the right mouse button first, then hold Alt and release the mouse button. If the icon cannot be matched to an app, the running app picker opens.

Open the app, right-click the macos controls tray icon, and choose «Приложения и рабочие столы…» (Apps and virtual desktops). Select the app and desktop, then save. Choose «Текущий стол при запуске (без правила)» to clear the rule.

The utility moves each new window when it first appears and leaves the active desktop selected. You may briefly see the window on its original desktop. You can move existing windows manually. Rules persist across restarts, and you can choose a replacement if you delete the assigned desktop. Availability depends on your Windows build. Tested on Windows 11 build 26300.9974.

### Start automatically at sign-in

1. Save `macos controls.exe` in a folder where you plan to keep it.
2. Press **Win+R**, type `shell:startup`, and press **Enter** to open the current user's Startup folder.
3. Right-click inside the folder and select **New → Shortcut**. Point the shortcut to `macos controls.exe`.

The utility will start the next time you sign in to Windows. To disable automatic startup, delete the shortcut from that folder. [Microsoft instructions](https://support.microsoft.com/en-gb/windows/experience/startup-boot/configure-startup-applications-in-windows)

To build from source, run the PowerShell commands above on 64-bit Windows.
