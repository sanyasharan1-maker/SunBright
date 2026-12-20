# SunBright

Лёгкая нативная утилита в трее Windows (`~120 KB`, один `.exe` + классический установщик `SunBrightSetup.exe` `~168 KB`) для управления яркостью и контрастностью мониторов по **DDC/CI**, программной видео-гаммой и **плавного расписания яркости, контраста и гаммы по времени суток** — без раздутых комбайнов, лишнего расхода памяти и отвалов на китайских скалерах.

[Русский](#русский) | [English](#english) | [Скачать / Download (Pre-release)](https://github.com/sanyasharan1-maker/SunBright/releases)

---

## Русский

### Предыстория и почему вообще появился этот проект
Этот проект родился в тот момент, когда у меня окончательно подгорела жопа от того, как мой китайский монитор **Titan Army P27H2G** (DisplayPort, 165 Гц, вывод через встроенную графику AMD Radeon) «дружил» со старой заброшенной **MyMonic 1.4**. Программа давно не обновляется, тупит на ровном месте и регулярно теряет связь с монитором: ты крутишь ползунок подсветки — а на экране не меняется вообще ничего, и даже перезапуск программы помогает через раз.

Когда я полез смотреть альтернативы, легче не стало. Большинство аналогов — это либо переусложнённые комбайны с десятками вкладок и перегруженным интерфейсом, где чёрт ногу сломит, пока просто хочешь скрутить яркость на вечер; либо тяжёлые штуки (например, на Electron), которые висят в памяти как отдельный браузер и всё равно непонятно через какое место общаются с монитором, точно так же отваливаясь после сна.

Поэтому вместо костылей вроде перезапуска софта по таймеру мы вскрыли обмен по шине DDC/CI (`dxva2.dll` + AMD ADL I2C) на живом железе и нашли **настоящие причины**, почему китайские и бюджетные матрицы сходят с ума:

1. **Битые ответы на capabilities (`0xC026258B` / `0xC0262589`):** при опросе `GetMonitorCapabilities` и `GetCapabilitiesStringLength` контроллер `P27H2G` отдавал ошибку контрольной суммы DDC/CI (`0xC026258B`) или недопустимый байт команды (`0xC0262589`). Старые утилиты на этом либо спотыкались при запуске, либо получали кашу в буфере.
2. **Переполнение и сдвиг буфера скалера:** на этом мониторе одна операция записи `SetVCPFeature` физически занимает около **63 мс**. Когда тянешь ползунок мышкой без жёсткого троттлинга, поток команд забивает контроллер. В прямом дампе через AMD ADL было видно, как в ответ на запрос яркости `0x10` монитор выплёвывал сдвоенный хвост предыдущего ответа от `0x60` (`6E-88-02-00-60...`).
3. **Протухшие хендлы `PHYSICAL_MONITOR`:** кэширование хендлов с момента запуска приводило к тому, что после гашения экрана или перестройки видеодрайвера программа долбилась в мёртвый дескриптор, хотя сама шина оставалась живой (свежий хендл срабатывал за те же 63 мс).
4. **Задержка DisplayPort после сна (`2–3` секунды):** суточные логи показали, что после события включения экрана (`DISPLAY_STATE=1`) Windows создаёт `PHYSICAL_MONITOR` и присылает `WM_DISPLAYCHANGE` только через **2–3 секунды**. Если слать команды через `0.9 с` — система отвечает `0x0000001F` или не находит физический монитор.
5. **Отсечка Windows WDDM на гамме (`-46..-50`):** стандартная функция `SetDeviceGammaRamp` возвращала `FALSE`, когда линейный потолок опускался ниже `~0.50`.

### Что сделано в SunBright
Никаких комбайнов и лишнего веса — только то, что реально нужно каждый день, и железобетонная работа с DDC/CI:

- **Минимальный вес и нулевые зависимости:** один нативный `.exe` размером `~120 KB` (`122 880` байт) на встроенном в Windows 10/11 `.NET Framework 4.x`, плюс нативный установщик **`SunBrightSetup.exe`** (`~168 KB`, ставит в `Program Files\SunBright`, создаёт ярлыки, автозапуск и регистрирует штатное удаление в Windows; при установке `config.ini` хранится в `%AppData%\SunBright`, а при переносном запуске — рядом с `.exe`). Без Electron и фоновых служб; при открытом окне занимает ~39–45 МБ RAM, а свернувшись в трей в фоне сжимается до ~5 МБ.
- **Тема Windows и аккуратный дизайн Win 11:** автоматически подтягивает светлую или тёмную тему из настроек Windows (`AppsUseLightTheme` + смена на лету без перезапуска), с ручным переключением в Настройках; нативное DWM-скругление углов окна (`DWMWA_WINDOW_CORNER_PREFERENCE`), гладкие скруглённые кнопки, карточки, кастомные круглые ползунки в стиле микшера Windows 11 и меню трея.
- **Управление в один клик и сразу колесом мыши:**
  - Кликнул по иконке возле часов → открылась компактная панелька → **сразу крутишь колесо мыши** (даже не двигая курсор со значка трея) и регулируешь **Яркость** с шагом `5%`.
  - Навёл курсор на колонку **Контраст** — колесо крутит контраст (`5%`); навёл на **Гамму видео** — крутит программную гамму (`2`).
  - Зажал `Ctrl` — точная подстройка по `1`, `Shift` — средний шаг.
- **Плавное расписание по часам Windows + быстрый режим «☾ Ночь»:**
  - По умолчанию вшита суточная кривая яркости: `06:00 → 10%`, `09:00 → 80%`, `18:00 → 80%`, `21:00 → 20%`, `22:00 → 10%` (контраст и гамму по умолчанию не трогает).
  - Каждая точка в Настройках и `config.ini` поддерживает сразу **3 параметра** (`Время`, `Яркость`, `Контраст`, `Гамма`), пустые поля пропускаются. В Настройках есть пресет **«☾ Ночной профиль»** (`00:00–06:00 → Я:10% / К:30% / Г:-14`, а к `09:00` плавно обратно в `80% / 50% / 0`), а внизу главной панели — кнопка **«☾ Ночь»** (`0 / 30 / -14` в один клик).
  - В плавном режиме каждые 20 секунд сверяется с системными часами и незаметно для глаз подводит параметры между точками (есть и ступенчатый режим).
  - Если подкрутил любой ползунок руками или нажал «☾ Ночь» / «Сброс», авторегулировка уходит на паузу до смены часа или до нажатия кнопки **«Авто»** (и не слетает после сна/пробуждения).
- **Модель, тип кабеля и несколько мониторов:**
  - Заголовок и статус автоматически подтягивают модель экрана и провод подключения из Windows `DisplayConfig` (например, `P27H2G (DP)`, а также `HDMI`, `DVI`, `VGA`, `eDP`).
  - При 1 мониторе панелька остаётся максимально компактной. Если подключено **2+ монитора**, под шапкой появляется переключатель: управлять **всеми вместе** или **каждым по отдельности** (яркость, контраст и отдельная видео-гамма через `CreateDC` на каждый дисплей) с сохранением значений в `config.ini`.
- **Вылеченный движок DDC/CI и гаммы (`src/DdcController.cs`):**
  - Свежий `GetPhysicalMonitorsFromHMONITOR` + обязательный `DestroyPhysicalMonitors` на каждую операцию (никаких протухших хендлов).
  - В рабочем цикле полностью обходит `GetMonitorCapabilities` / `GetCapabilitiesStringLength`, обращаясь напрямую к VCP `0x10` и `0x12`.
  - Выделенный фоновый поток очереди с разделёнными блокировками (UI не подмораживается): склейка быстрых движений ползунка (`70 мс`), пауза `>= 110 мс` между транзакциями, `4` попытки (`200 / 450 / 900 мс`), отложенная read-back сверка `GetVCP` для яркости и контраста, нормализация по реальному `max` монитора и автосброс зависшего буфера скалера при ошибках протокола (`0xC0262589` / `0xC026258B`).
  - Отслеживает `GUID_CONSOLE_DISPLAY_STATE`: не долбит спящий экран (`0`), после включения (`1`) ждёт `2500 мс` до подъёма DisplayPort и через `6 с` делает контрольную сверку `0x10` и `0x12`.
  - «Гамма видео» (`-50..+50`) работает по степенной кривой с потолком `>= 0.565` на `-50`, проходит проверку WDDM во всём диапазоне без `FALSE` и сбрасывается в `0` при выходе из программы.
- **Автозапуск из коробки:** при первом старте сам прописывается в `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\SunBright` (легко отключается в «Настройках»).
- **Язык интерфейса (RU / EN):** автоматически подхватывает язык системы Windows (для русской Windows — русский, для всех остальных — английский), при желании язык переключается на лету в «Настройках».

### Скачать и установить
Готовые тестовые сборки (`Pre-release`, пока проверены только на мониторе автора `Titan Army P27H2G`) доступны в разделе **[GitHub Releases](https://github.com/sanyasharan1-maker/SunBright/releases)**:
- **[SunBrightSetup.exe (v1.0.2-test)](https://github.com/sanyasharan1-maker/SunBright/releases/download/v1.0.2-test/SunBrightSetup.exe)** — классический установщик (ставит в `Program Files\SunBright`, создаёт ярлыки, автозапуск и штатное удаление в Windows).
- **[SunBright.exe (v1.0.2-test)](https://github.com/sanyasharan1-maker/SunBright/releases/download/v1.0.2-test/SunBright.exe)** — переносная (portable) версия в одном файле.

### Сборка из исходников
Никаких сторонних SDK — `build.bat` использует `csc.exe` из штатного `.NET Framework 4.x`, который уже есть в Windows, и собирает сразу оба файла (`SunBright.exe` и `SunBrightSetup.exe`):
```bat
build.bat
```
Только сборка без запуска:
```bat
build.bat --no-run
```

### Ваш китайский или капризный монитор моросит, отваливается или не подхватывается?
У каждой китайской или бюджетной матрицы свои причуды прошивки, таймингов шины и VCP-кодов. В `SunBright` встроен безопасный **read-only сборщик диагностики** (настройки монитора не меняются):

1. **Через интерфейс:** ПКМ по иконке в трее → **«Снять отчёт о мониторе (DDC/CI)...»** (или кнопка **«Лог»** → **«Снять диагностику монитора»**) → **«Сохранить в файл...»** / **«Копировать всё»**.
2. **Через консоль:**
   ```bat
   SunBright.exe --diag
   ```
   (сохранит файл `SunBright_diag_YYYYMMDD_HHmmss.txt` рядом с `.exe`, либо на Рабочем столе, если программа установлена в `Program Files`; работает даже при уже запущенной программе в трее).

**Присылайте снятый лог в [Issues](https://github.com/sanyasharan1-maker/SunBright/issues)** — посмотрим модель, порт, Win32-коды ошибок и поведение вашего контроллера, чтобы разобраться и добавить поддержку под ваши дисплеи.

### Лицензия и авторство
- **Лицензия:** [MIT License](LICENSE) — свободное распространение и модификация с сохранением указания авторства.
- **Идея, постановка задачи, все боли с железом, тестирование и отладка на реальном мониторе** — мои (автор проекта).
- **Весь код** собран и написан в паре с ИИ-агентом (**Google Antigravity**).

---

## English

### Backstory & Why This Exists
This project was born out of pure frustration watching my Chinese **Titan Army P27H2G** monitor (DisplayPort, 165 Hz, driven via integrated AMD Radeon graphics) fight with the abandoned **MyMonic 1.4** utility. That old tool hasn't been updated in years, hangs for no reason, and randomly drops the DDC/CI connection — you drag the slider, nothing changes on the screen, and restarting the app only works half the time.

Looking at existing alternatives didn't help much either. Most competitors are either bloated Swiss-army knives with overloaded UIs where you need a manual just to dim your screen before bed, or heavy Electron-based apps eating megabytes of RAM while talking to hardware through murky abstractions — and still dropping DDC/CI after display sleep.

Instead of dumb timer-based app-restart hacks, we captured raw DDC/CI traffic (`dxva2.dll` + AMD ADL I2C) on real hardware and found the **actual root causes** behind Chinese/budget scaler dropouts:

1. **Broken capabilities replies (`0xC026258B` / `0xC0262589`):** querying `GetMonitorCapabilities` and `GetCapabilitiesStringLength` made the `P27H2G` controller fail with `0xC026258B` (DDC/CI checksum mismatch) or `0xC0262589` (invalid DDC/CI command byte).
2. **Scaler buffer saturation & desync:** a single `SetVCPFeature` call on this panel takes around **63 ms**. Dragging a slider without strict throttling floods the bus. In direct AMD ADL I2C dumps, requesting brightness `0x10` caused the scaler to return a doubled tail of the previous `0x60` reply (`6E-88-02-00-60...`).
3. **Stale `PHYSICAL_MONITOR` handles:** caching monitor handles since startup caused old tools to write into dead handles after screen blanking or GPU driver resets, even while fresh handles worked in 63 ms.
4. **Slow DisplayPort wake-up (2–3 seconds):** 24-hour logs proved that after `DISPLAY_STATE=1`, Windows finishes creating `PHYSICAL_MONITOR` (`WM_DISPLAYCHANGE`) roughly **2–3 seconds** later. Sending DDC commands at `0.9 s` hits `0x0000001F` or missing physical monitors.
5. **Windows WDDM gamma cutoff (`-46..-50`):** `SetDeviceGammaRamp` rejected software dimming tables (`FALSE`) when the linear ceiling went below `~0.50`.

### What SunBright Delivers
No bloat, no heavy frameworks — just fast, reliable daily control engineered around real DDC/CI hardware quirks:

- **Tiny native footprint:** single `~120 KB` (`122,880` bytes) executable built on the built-in Windows 10/11 `.NET Framework 4.x`, plus a native **`SunBrightSetup.exe`** installer (`~168 KB`, installs to `Program Files\SunBright`, adds shortcuts, autostart, and Windows Apps & Features uninstaller; stores `config.ini` in `%AppData%\SunBright` when installed, or next to the `.exe` in portable mode). No Electron or background services (~39–45 MB RAM when open, trims down to ~5 MB working set when idle in the tray).
- **Windows Theme & Win 11 Rounded UI:** automatically adapts to Windows Light or Dark mode (`AppsUseLightTheme`, switching live on theme change) with manual override in Settings; native DWM rounded corners (`DWMWA_WINDOW_CORNER_PREFERENCE`), anti-aliased rounded buttons, cards, Windows 11-style round sliders, and tray context menu.
- **One-click popup + instant mouse-wheel control:**
  - Click the tray icon and **immediately scroll the mouse wheel** (even without moving the cursor off the tray icon) to adjust **Brightness** (`5%` step).
  - Hover over **Contrast** to scroll contrast (`5%`), or **Video Gamma** (`2`).
  - Hold `Ctrl` for `1`-unit fine steps or `Shift` for medium steps.
- **Smooth time-of-day schedule (Windows clock) + one-click "☾ Night" mode:**
  - Default brightness curve: `06:00 → 10%`, `09:00 → 80%`, `18:00 → 80%`, `21:00 → 20%`, `22:00 → 10%` (leaves contrast and gamma untouched by default).
  - Schedule points support all **3 metrics** (`Time`, `Brightness`, `Contrast`, `Gamma`; empty Contrast/Gamma cells are skipped). Includes a **☾ Night profile** preset in Settings (`00:00–06:00 → 10% / 30% / -14`, smoothly ramping back to `80% / 50% / 0` by `09:00`) and a **☾ Night** button (`0 / 30 / -14`) on the popup bar.
  - Smooth mode checks the clock every 20 seconds and gradually interpolates along the curve (step-only mode is also available).
  - Manual slider changes or clicking **☾ Night** / **Reset** pause the schedule until the next hour or until you click **Auto** (and survive display sleep/wake).
- **Model, cable tag & multi-monitor support:**
  - Automatically reads the real monitor name and cable interface from Windows `DisplayConfig` (e.g., `P27H2G (DP)`, `HDMI`, `DVI`, `VGA`, `eDP`).
  - Stays minimal with 1 monitor. With **2+ monitors**, a compact selector lets you control **All** together or **each display individually** (DDC/CI brightness, contrast, and per-display Video Gamma via `CreateDC`), saving per-monitor states in `config.ini`.
- **Hardened DDC/CI & gamma engine (`src/DdcController.cs`):**
  - Fresh `GetPhysicalMonitorsFromHMONITOR` + `DestroyPhysicalMonitors` on every transaction (no stale handles).
  - Skips `GetMonitorCapabilities` / `GetCapabilitiesStringLength` during normal operation; talks directly to VCP `0x10` and `0x12`.
  - Dedicated background worker queue with separated queue/bus locks (no UI freezes), `70 ms` debounce, `>= 110 ms` minimum bus interval, `4` retries (`200 / 450 / 900 ms` backoff), delayed `GetVCP` read-back verification for brightness and contrast, automatic `max != 100` scaling, and throttled DDC/CI buffer flush on protocol errors (`0xC0262589` / `0xC026258B`).
  - Tracks `GUID_CONSOLE_DISPLAY_STATE`: avoids spamming sleeping screens (`0`), waits `2500 ms` after wake (`1`) for DisplayPort link recovery, and runs a 6-second post-wake verification on `0x10` and `0x12`.
  - Video Gamma (`-50..+50`) uses a power curve keeping the ceiling `>= 0.565` at `-50` so Windows WDDM `SetDeviceGammaRamp` never rejects it, and resets to `0` on app exit.
- **Auto-start out of the box:** registers `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\SunBright` automatically on first launch (can be toggled in Settings).
- **Automatic UI language (RU / EN):** detects Windows display language automatically (Russian on Russian Windows, English everywhere else), with a manual override in Settings applied on the fly.

### Download & Install
Pre-built test releases (`Pre-release`, currently verified only on the author's `Titan Army P27H2G` display) are available on **[GitHub Releases](https://github.com/sanyasharan1-maker/SunBright/releases)**:
- **[SunBrightSetup.exe (v1.0.2-test)](https://github.com/sanyasharan1-maker/SunBright/releases/download/v1.0.2-test/SunBrightSetup.exe)** — classic Windows installer (installs to `Program Files\SunBright`, adds shortcuts, autostart, and standard Windows uninstaller).
- **[SunBright.exe (v1.0.2-test)](https://github.com/sanyasharan1-maker/SunBright/releases/download/v1.0.2-test/SunBright.exe)** — standalone portable executable.

### Building from Source
No external SDKs required — `build.bat` uses the built-in Windows `.NET Framework 4.x` `csc.exe` and compiles both `SunBright.exe` and `SunBrightSetup.exe`:
```bat
build.bat
```
Build without launching:
```bat
build.bat --no-run
```

### Your Chinese or finicky monitor dropping out or not detected? Send a log!
Different budget monitors come with their own scaler firmware quirks, I2C/AUX timings, and VCP bugs. `SunBright` includes a safe **read-only diagnostic reporter** (it never alters your monitor settings):

1. **From UI:** Right-click the tray icon → **Run monitor diagnostic report (DDC/CI)...** (or click **Log** → **Run monitor diagnostics**) → **Save to file...** or **Copy all**.
2. **From CLI:**
   ```bat
   SunBright.exe --diag
   ```
   (writes `SunBright_diag_YYYYMMDD_HHmmss.txt` next to the `.exe`, or on the Desktop when installed in `Program Files`; works even while the tray app is already running).

**[Open an Issue](https://github.com/sanyasharan1-maker/SunBright/issues) and share your diagnostic log** — we'll inspect the error codes, timings, and controller behavior and add support for your display.

### License & Honest Credits
- **License:** [MIT License](LICENSE) — free to use, modify, and distribute with attribution.
- **Idea, problem statement, real-hardware pain, testing, and debugging:** project author.
- **All source code:** written and built together with an AI coding agent (**Google Antigravity**).
