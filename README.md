# PC Rest

[Руководство (PDF)](Docs/PCRest-1.8.3.ru.pdf) · [English guide (PDF)](Docs/PCRest-1.8.3.en.pdf) · [DOCX на русском](Docs/PCRest-1.8.3.ru.docx) · [English DOCX](Docs/PCRest-1.8.3.en.docx)

## Заряд геймпада и справка в 1.8.3

В **Геймпады → Заряд в трее** выбери вид значка. По умолчанию остаётся обычный значок PC Rest и опрос заряда выключен. Для DualSense, DualSense Edge и DualShock 4 можно показывать примерный процент или шкалу. Для Xbox предусмотрена шкала из четырёх состояний по данным [XInput](https://learn.microsoft.com/en-us/windows/win32/api/xinput/ns-xinput-xinput_battery_information). Если геймпад или драйвер не передаёт заряд, остаётся стандартный значок.

Можно оставить показания только в подсказке, задать интервал от 5 до 60 секунд, выбрать самый низкий заряд, чередование, семейство или номер Xbox. Красная подсветка срабатывает на выбранном пороге PlayStation или низком уровне Xbox. Голубая обозначает зарядку. Если по Bluetooth у PlayStation показаний нет, попробуй расширенные отчёты. Они могут повлиять на работу игр. Чтобы вернуться к обычному режиму, сними флажок и переподключи геймпад.

В **Настройки → Формат справки** можно выбрать PDF (по умолчанию) или DOCX. Для работы без интернета положи руководство нужной версии рядом с PCRest.exe.

## Пресеты и автоматизация в 1.8.0

Вверху окна открой **Команды**. Выбери готовый пресет, игровой профиль или добавляй действия по одному. Их можно переставить, задать паузу в миллисекундах (`delay=2000`) и выбрать конкретный экран (его код `display=…` будет подставлен автоматически). Скопируй всю команду для окна «Выполнить», только аргументы для лаунчера или создай ярлык. Кнопка **Справка** открывает отдельное руководство на языке программы. Горячие клавиши для этих кнопок не резервируются.

В **Пресеты → Создать** задай имя и выбери **Изменить шаги**. Выбери действие, укажи параметры и нажми **Добавить в конец**. Чтобы изменить шаг, выдели его в списке и нажми **Заменить выбранный шаг** после правки. Порядок меняют кнопки **Выше** и **Ниже**. Вернись **К пресету** и нажми **Сохранить пресет**. Станут доступны создание ярлыка на рабочем столе и копирование аргументов. После переименования обнови ярлык.

- **Игра на ТВ**. Выбери «Только выбранный экран» и телевизор, добавь паузу в 2000 мс, включи мышь на геймпаде и добавь запуск EXE с аргументами. PC Rest дождётся закрытия приложения и дочерних процессов, затем вернёт исходный рабочий стол и режим мыши.
- **Смена разрешения и частоты**. Задай режим и игру на вкладке **Игры**, затем добавь шаг **Запустить игровой профиль**. Внутри пресета после игры возвращаются фактический режим и HDR перед этим шагом. При отдельном запуске профиля по-прежнему действуют его настройки возврата.
- **Ограничение CPU**. Перед шагом запуска добавь временный лимит в процентах или МГц. Для игр, которые запускаются отдельно, открой **Компьютер → Ограничение CPU → По приложениям**, добавь EXE и нажми **Применить**. Пока PC Rest работает, он проверяет полные пути запущенных программ раз в две секунды. Лимит действует на весь компьютер до закрытия последнего совпавшего процесса. Ручной лимит и его таймер сохраняются.

Перед каждым запуском PC Rest запоминает изменения экранов, HDR, мыши и лимитов CPU, после выхода отменяет их в обратном порядке и переходит к следующим шагам. При ошибке выполнение прерывается. Шаги без последующего запуска остаются в силе. Сон, блокировку и отключение устройств автоматически отменить нельзя.

```bat
PCRest.exe -execute preset "Игра на ТВ"
PCRest.exe -execute action next-display mouse-on
PCRest.exe -execute action cpu-off
```

Команда `preset` ищет сохранённый пресет по имени без учёта регистра. Команда `action` принимает одно или несколько действий по порядку. Доступны `next-display`, `mouse-on`, `mouse-off`, `cpu-on` (сохранённый предел до ручного снятия), `cpu-off`, `hdr-on`, `hdr-off`, `hdr-toggle`, `black-screen`, `displays-off`, `disconnect-gamepads`, `lock`, `sleep`. Для конкретного экрана и параметров запуска используй именованный пресет. Команда передаётся работающей копии PC Rest или запускает PC Rest в трее. Одновременно выполняется один пошаговый пресет. Чтобы прервать его и вернуть временные настройки, выбери **Остановить пресет** в меню трея. Уже запущенная игра останется открытой.

В **1.7.4** у каждого профиля на вкладке **Игры** есть поле **Аргументы запуска игры**. Введи параметры так, как указал бы их после имени EXE. Они применяются при запуске кнопкой, хоткеем, ярлыком или из командной строки. Для игр из библиотеки Steam PC Rest автоматически включает **Запуск через Steam** и передаёт клиенту аргументы игры. Для прямого запуска EXE сними галочку и сохрани профиль. У обычных игр галочка снята и недоступна. Если EXE передаёт запуск Steam, PC Rest удерживает режим экрана до выхода из игры. При долгом запуске ожидание можно отменить и вернуть экран.

В **1.7.3** для LG 45GX950A появился источник **Dual Modes · монитор**. В игровом профиле выбери двойной режим до 330 Гц при запуске и основной до 165 Гц после выхода. Для переключения без запуска игры задай ту же пару и хоткей в **Ручном переключении**. Windows сохраняет своё разрешение рабочего стола для каждого режима. Реализованы две команды VCP B1, опубликованные для этой модели. [ColorControl 10.4](https://github.com/Maassoft/ColorControl/releases/tag/v10.4.0.0)

В **Настройки → Диагностика** видны режимы Windows и сохранённые форматы. Выбери дисплей и нажми **Опросить монитор**, чтобы добавить его ответ по DDC/CI. Можно выделить и скопировать строки, скопировать весь отчёт или сохранить его в TXT. Чтобы сравнить два состояния, сохрани первый отчёт, переключи монитор и повтори опрос.

В **1.7.2** игровой профиль задаёт HDR для выбранного монитора отдельно **при запуске** и **после выхода**. По умолчанию в обеих колонках стоит **Как до запуска профиля**. PC Rest запоминает HDR перед переключением, применяет режим монитора или разрешение Windows, затем нужное состояние HDR и запускает игру. После выхода он применяет выбранный режим возврата и его настройку HDR.

В **1.7.1** при аппаратном переключении Dual Modes PC Rest меняет только формат монитора. Windows и видеодрайвер восстанавливают свои параметры рабочего стола отдельно для каждого режима. Например, для режима 165 Гц можно выбрать 3840×2160, а для режима 330 Гц — 1920×1080 или NVIDIA DLDSR. Это работает и в игровых профилях, и при ручном переключении. Чтобы профиль сам задавал разрешение и частоту, выбери **Windows · драйвер**.

PC Rest сохраняет список режимов каждого обнаруженного активного монитора в реестре или в переносном INI. После перезапуска вкладки **Профили запуска** и **Ручное переключение** открывают сохранённый список без опроса монитора по видеокабелю. Кнопка **Обновить** перечитывает режимы выбранного экрана. Если подключить новый экран, PC Rest прочитает его отдельно, в том числе при работе в трее.

Редактор игровых профилей спрашивает об отмене, только если в профиле остались изменения. Можно щёлкнуть в пустом поле или вернуть прежнее значение, а затем выбрать другой профиль или закрыть окно без подтверждения.

В **1.7** сохранённый игровой профиль запускается по имени из командной строки, в том числе при закрытом PC Rest.

~~~cmd
PCRest.exe -execute game-profile "Q2PRO-X"
~~~

На вкладке **Игры** выбери профиль и нажми **Ярлык на рабочем столе**. PC Rest подставит путь к своей копии и название профиля. При наведении на кнопку видна команда для этого профиля. Для запуска из серверного браузера укажи в нём путь к PCRest.exe и вставь текст из поля **Аргументы**. Кнопка **Копировать** переносит этот текст в буфер обмена. Имена сравниваются без учёта регистра. После переименования профиля создай новый ярлык по имени.

На вкладке **Игры** выбери монитор, режимы **При запуске** и **После выхода**, укажи EXE и сохрани профиль. Для нового профиля PC Rest выбирает текущий основной монитор Windows. Игра запускается после подтверждения запрошенного режима. Когда игра и её дочерние процессы завершатся, PC Rest вернёт выбранный режим. Для игр с отдельным клиентом указывай EXE самой игры. Количество профилей не ограничено. Для каждого можно назначить сочетание клавиатуры или геймпада и создать ярлык на рабочем столе.

В **1.8.2** исправлен поиск физического монитора через Windows DDC/CI. Если для LG 39GX950B сохранился только список драйвера из старой версии, PC Rest один раз повторит поиск аппаратных форматов при выборе монитора. В **Игры → Ручное переключение** выбери **Dual Modes · монитор**. Если монитор предлагает оба формата, можно переключать полную ширину и 16:9 при одинаковой частоте 165 Гц. Если список пуст, нажми **Обновить** и проверь ответ в **Настройки → Диагностика → Опросить монитор**.

**Источник режимов** задаётся для игрового профиля и отдельно для ручного переключения. Если PC Rest распознаёт протокол монитора и считывает его форматы, по умолчанию выбран **Dual Modes · монитор**. На LG UltraGear 39GX950B это даёт доступ к аппаратным форматам 165/330 Гц по видеокабелю. Источник **Windows · драйвер** показывает разрешения и доступные для каждого из них частоты. PC Rest применяет и проверяет такие режимы через Windows. Если прямое управление недоступно, автоматически выбирается драйвер.

Для отдельного хоткея открой **Игры → Ручное переключение**, выбери монитор и два разных формата, назначь сочетание и нажми **Сохранить**. Бинд чередует форматы в том числе из трея и во время игры. Профиль или EXE для него не требуется.

**Компьютер → Приостановить автосон**. Включай и снимай паузу в окне, через трей или назначенной комбинацией клавиатуры или геймпада. Начиная с 1.8.1 PC Rest запоминает выбор в реестре или INI и возобновляет паузу после перезапуска, обновления или пробуждения. Чтобы программа запускалась при входе в Windows, отдельно включи автозапуск. При выходе из PC Rest и на время сна запрос питания снимается. Повтор запроса по умолчанию происходит раз в минуту. Чёрная заливка OLED работает во время паузы.

На время паузы PC Rest приостанавливает обычную заставку в текущем сеансе Windows. Её сохранённые настройки и таймер остаются прежними. Если заставка защищена паролем или обнаружена политика организации, в окне появится пояснение. Windows продолжает применять обязательную блокировку сеанса.

В **1.6.1** в разделе **Настройки → Хранение настроек** выбери реестр Windows или **INI рядом с PCRest.exe**. При переключении **Да** копирует текущие настройки в выбранное хранилище, **Нет** открывает его собственный профиль (или начальные значения), **Отмена** сохраняет текущий режим. Профиль версии 1.6 при первом обычном запуске импортируется из прежних JSON-файлов в реестр текущего пользователя.

Для переноса скопируй **PCRest.exe** и **PCRest.ini** в одну доступную для записи папку. Для нового портативного профиля можно положить пустой **PCRest.ini** рядом с EXE до первого запуска. При возврате к реестру прежний INI сохраняется как **PCRest.ini.bak**. Бинды, пресеты и правила для программ входят в профиль. Системные параметры Windows, например автозапуск, относятся к конкретному ПК. Кнопка **Проект на GitHub** находится в **Настройках**.

В **1.6** на вкладке **Привязки** можно сохранить до десяти правил. Введи название, в поле **Чем вызвать** запиши клавишу, сочетание клавиатуры или кнопки геймпада. В поле **Что отправить** нажми нужные клавиши на клавиатуре и сохрани правило. Например, для оверлея с горячей клавишей `Ctrl+O` укажи `D-pad ← + PS` на входе и `Ctrl+O` на выходе. Каждый бинд срабатывает один раз за нажатие, в том числе из трея. Несколько входов могут отправлять одинаковую комбинацию. Сними отметку **Правило включено** и сохрани, чтобы временно освободить бинд.

В **1.52** открой **Компьютер → Ядра программ**, добавь EXE и щелчком выдели физические ядра, которые приложение должно обходить. **Определить по WHEA** читает сохранённые в журнале «Система» процессорные события 18 и 19 о сбоях TLB, кэша и внутренней чётности. Для каждого ядра показаны число записей, число за последние 30 дней и последняя дата. **Выбрать предложенные** добавляет ядра со свежими записями в черновик. **Применить** включает правило. Ошибки WHEA помогают выбрать кандидата для проверки, но сами по себе не подтверждают деградацию.

Правило действует для программ твоего сеанса по полному пути к EXE. PC Rest проверяет работающие процессы сразу, а новые — раз в три секунды, в том числе в трее. При полном выходе уже применённая привязка сохраняется, проверка новых запусков возобновляется при следующем старте PC Rest. **Вернуть как было** отменяет правило и восстанавливает прежнюю привязку работающих процессов. Windows и драйверы продолжают использовать свои ядра. Поддерживается одна группа процессоров (до 64 логических CPU).

Дочерние процессы могут унаследовать привязку от выбранного EXE. Если после отмены правила такой процесс продолжает обходить ядра, перезапусти его из программы с восстановленной привязкой. [Наследование привязки в Windows](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-setprocessaffinitymask#remarks)

PC Rest управляет дисплеями, системным сном и Bluetooth-геймпадами. Запускай `PCRest.exe`. Параметры DisplayRest подхватываются при запуске. [Релизы для Windows x64](https://github.com/Quake-Journey/DisplayRest/releases)

В версии 1.5 открой **Дисплеи → Вывод на экран**. Вверху указано число подключённых экранов, ниже видны их названия и состояние. Выбери телевизор и назначь, например, `Back + A`, затем выбери монитор ПК и назначь `Back + Y`. Каждое сочетание выводит рабочий стол только на свой экран. Можно назначить и один бинд на **Экраны по кругу**. Он проходит по всем подключённым экранам в порядке списка, а если рабочий стол показан на нескольких экранах, начинает с первого. Отсоединённый экран с сохранённым биндом остаётся в списке и пропускается при переключении.

Во вкладке **Геймпады → Геймпад как мышь** назначь сочетание для включения и выключения режима. Правый стик управляет указателем, RT/R2 нажимает левую кнопку мыши, LT/L2 — правую. Удерживай RT/R2 и двигай стик для перетаскивания. Если курок входит в комбинацию, быстрое нажатие одного курка даёт обычный клик, а нажатие всей комбинации вызывает назначенное действие. Уже начатое перетаскивание продолжается до отпускания курка. Бинд на одиночный курок действует при выключенной эмуляции мыши; бинд переключения самого режима работает в обоих режимах. Поддерживаются XInput, DualShock 4 и DualSense.

- **Дисплеи.** Горячая клавиша переключает экраны между отключением и пробуждением. Мышь и клавиатура настраиваются отдельно. Таймер от сети и от батареи записывается в активную схему питания Windows. Для HDR можно выбрать один дисплей или все поддерживаемые и назначить отдельную горячую клавишу.
- **Заставка.** Здесь можно включить заставку Windows и задать время бездействия в минутах или в формате ч:мм:сс. Для OLED кнопка «Включить сейчас» заливает все дисплеи чёрным и скрывает указатель. Вернуться можно повторным нажатием назначенного сочетания, клавишей Esc или щелчком мыши. Действие «Чёрный экран» доступно и в пресетах.
- **Компьютер.** Ручная кнопка переводит ПК в системный сон после подтверждения. Горячая клавиша действует сразу. В версии 1.51 в разделе **Ограничение CPU** можно ввести предел в процентах производительности или в МГц. Режим **До ручной отмены** сохраняет лимит в текущей схеме питания после выхода из программы и перезагрузки. Кнопка **Вернуть как было** восстанавливает прежние значения для сети и батареи, даже после нескольких изменений лимита. Для временного режима укажи длительность в минутах. Таймер работает в трее, а полный выход из PC Rest завершает его досрочно. Назначенное сочетание клавиатуры или геймпада включает последние применённые параметры и при повторном нажатии возвращает исходные.
- **Геймпады.** Кнопка и горячая клавиша разрывают соединение с выбранным распознанным контроллером Bluetooth Classic или со всеми такими контроллерами. Сопряжение сохраняется. Поддержка зависит от режима соединения контроллера и драйвера Bluetooth. [Документация Bluetooth в Windows](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothfindfirstdevice).
- **Пресеты.** До 10 наборов с названием, описанием, последовательностью шагов и необязательной горячей клавишей. HDR и геймпады используют устройства, выбранные на своих вкладках. Сохранённые пресеты доступны в меню трея.
- **Настройки.** Закрытие окна в трей включено по умолчанию. Запуск в трее, автозапуск и автообновление из GitHub Releases включаются отдельно. Язык можно сменить между русским и английским или оставить системный. Команда «Закрыть PC Rest» доступна в меню трея и на панели задач. Кнопка в настройках запрашивает подтверждение выхода.

PC Rest проверяет конфликты со своими действиями, пресетами и глобальными регистрациями Windows. Для `F12` и сочетаний только из модификаторов Windows не предоставляет проверку регистрации. Отдельные приложения могут обрабатывать клавиши напрямую. [Документация RegisterHotKey](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey).

В **Настройках** выбери частоту проверки стабильных выпусков GitHub раз в час, раз в 12 часов или раз в сутки (по умолчанию). В 1.8.1 опция **Обновлять автоматически** управляет установкой. При включённой опции открытое окно настроек и пауза автосна не мешают установке. Сохрани незавершённые правки и дождись окончания активного пресета. После проверки файла PC Rest перезапустится в трее.

Если опция выключена, появится окно с описанием изменений. Выбери **Обновить** или **Отложить обновление**. Закрытие окна тоже откладывает напоминание об этой версии на выбранный интервал. Кнопка **Проверить обновления** позволяет вернуться к предложению раньше.

На любом действии или пресете нажми «Назначить», удержи нужные кнопки одного геймпада и отпусти их. Например, `D-pad ↓ + Start` (`Options` на DualShock и DualSense) можно назначить на «Отключить геймпады». В строке хранится одно назначение. Геймпад работает и в трее. PC Rest проверяет совпадения между своими назначениями, а игры могут одновременно получать те же кнопки. [Raw Input](https://learn.microsoft.com/en-us/windows/win32/inputdev/raw-input), [XInput](https://learn.microsoft.com/en-us/windows/win32/xinput/getting-started-with-xinput).

## Сборка / Build

К выпуску `v1.8.3` приложи пять отдельных файлов с исходными именами — `PCRest.exe`, `PCRest-1.8.3.ru.pdf`, `PCRest-1.8.3.en.pdf`, `PCRest-1.8.3.ru.docx`, `PCRest-1.8.3.en.docx`. После обновления вспомогательный процесс загружает недостающие руководства выбранного формата на обоих языках из того же выпуска с проверкой SHA-256. Кнопка справки может повторить загрузку нужного языка. При отсутствии прав на запись рядом с EXE используется папка `%LOCALAPPDATA%\DisplayRest\Help`.

Понадобятся Windows x64, .NET SDK 10 и инструменты Visual Studio 2022 с компонентом «Разработка классических приложений на C++». Готовый Native AOT EXE запускается без установки.

Requires Windows x64, the .NET 10 SDK, and Visual Studio 2022 Build Tools with the Desktop development with C++ workload. The published Native AOT EXE runs without installation.

```powershell
dotnet publish -c Release -o release
```

Номер версии берётся из `DisplayRest.csproj`.

## English

### Controller battery and help in 1.8.3

Open **Gamepads → Battery in tray**. Monitoring is off by default. Choose a number or gauge for estimated DualSense, DualSense Edge and DualShock 4 charge. The Xbox gauge uses the four levels reported by [XInput](https://learn.microsoft.com/en-us/windows/win32/api/xinput/ns-xinput-xinput_battery_information). If a driver or controller provides no reading, PC Rest keeps its standard icon.

You can show readings only in the tooltip, check every 5 to 60 seconds, show the lowest charge, cycle through controllers, or choose a family or Xbox slot. Red indicates low charge and blue means charging. If PlayStation readings are missing over Bluetooth, try extended reports. This can affect game compatibility. To revert, clear the option and reconnect the controller.

### Presets and automation in 1.8.0

Open **Commands** to pick a saved preset, choose a game profile or combine actions. Reorder actions, insert a delay in milliseconds (`delay=2000`) or pick a screen to generate its `display=…` identifier. Copy the full command for Windows Run, copy only the arguments for a launcher or create a shortcut. **Help** opens a separate guide in the app language. Neither button reserves a hotkey.

Choose PDF (default) or DOCX in **Settings → Guide format**. After an update a separate process downloads both languages in the selected format for that release and verifies file sizes and SHA-256 digests. Help can retry a missing language. For offline use, keep the guide beside PCRest.exe.

Choose **Presets → New**, enter a name and select **Edit steps**. Configure each action and choose **Append step**. Select a step to replace, remove or move it. Choose **Back to preset → Save preset** to enable the desktop shortcut and copy buttons. Recreate the shortcut if you rename the preset.

- **Play on TV**. Select the TV as the only display, add a 2000 ms delay, enable the gamepad mouse and launch an EXE with optional arguments. PC Rest waits for the application and its children to exit, then restores your original desktop and mouse mode.
- **Resolution and refresh rate**. Configure a profile under **Games** and add **Launch game profile**. Inside a preset, the profile restores the actual display mode and HDR it found before launch. A standalone profile still uses its configured return settings.
- **CPU limit**. Add a percentage or MHz limit before a launch. To cover games started outside PC Rest, open **Computer → CPU limit → By application**, add their EXE files and choose **Apply**. PC Rest checks running applications by full path every two seconds. The system-wide limit lasts until the last matching process exits. Existing manual limits and their timers are preserved.

Each launch ends a group of steps. On exit, PC Rest reverses that group's display, HDR, gamepad mouse and CPU changes before continuing. Errors stop the sequence. Changes without a subsequent launch remain in effect. Sleep, locking and disconnecting devices cannot be automatically undone.

```bat
PCRest.exe -execute preset "Play on TV"
PCRest.exe -execute action next-display mouse-on
PCRest.exe -execute action cpu-off
```

Use `preset` with a saved name (case insensitive) or `action` with one or more ordered commands. Available commands are `next-display`, `mouse-on`, `mouse-off`, `cpu-on` (saved limit until removed), `cpu-off`, `hdr-on`, `hdr-off`, `hdr-toggle`, `black-screen`, `displays-off`, `disconnect-gamepads`, `lock` and `sleep`. Use a named preset to select a specific display or configure an application launch. Commands go to the running instance or start PC Rest in the tray. One sequence runs at a time. Choose **Stop preset** in the tray menu to cancel the sequence and restore temporary settings. A running game stays open.

In **1.7.4**, each **Games** profile has a **Game launch arguments** field. Enter the arguments as they would appear after the executable name. They apply when starting the profile from the UI, a hotkey, a desktop shortcut or the PC Rest command line. PC Rest automatically selects **Launch through Steam** for installed Steam games and passes the arguments to the client. To run the selected EXE directly, clear the checkbox and save the profile. For other games the checkbox is unchecked and disabled. If the executable hands off to Steam, PC Rest holds the display mode until the game exits. A slow launch shows a cancellable wait dialog.

In **1.7.3**, select **Dual Modes · monitor** for the LG 45GX950A. In a game profile choose Dual Mode (up to 330 Hz) on launch and Native (up to 165 Hz) after exit. For a standalone hotkey, choose the same pair under **Manual switching**. Windows retains control of desktop resolution in each mode. PC Rest implements the two VCP B1 commands documented for this model. [ColorControl 10.4](https://github.com/Maassoft/ColorControl/releases/tag/v10.4.0.0)

Open **Settings → Diagnostics** to see Windows display modes and cached formats. Select a display and click **Query monitor** to include its live DDC/CI reply. Copy selected lines or the whole report, or save a TXT file. To compare two states, save the first report, switch the monitor and query it again.

In **1.7.2**, each game profile has separate HDR settings for its selected monitor **on launch** and **after exit**. Both default to **Match pre-launch HDR**. PC Rest records HDR before switching, applies the monitor mode or Windows resolution, sets HDR if needed, then starts the game. After exit, it applies the return mode and its HDR setting.

In **1.7.1**, hardware Dual Modes switching changes only the monitor format. Windows and the graphics driver restore their desktop settings separately for each mode. For example, the 165 Hz mode can use 3840×2160 and the 330 Hz mode can use 1920×1080 or an NVIDIA DLDSR resolution. This applies to game profiles and manual switching. Select **Windows · driver** to have the profile set a specific resolution and refresh rate.

PC Rest saves each active monitor’s mode list in the registry or the portable INI file. After a restart, game profiles and manual switching use that list without querying the monitor over the video cable. Click **Refresh** on either page to reread the selected display. Plugging in a new display reads its modes separately, even while PC Rest is in the tray.

The game profile editor asks before discarding changes only when the profile still has edits. You can click an empty field or revert a value, then switch profiles or close the window without a prompt.

In **1.7**, run a saved game profile by name from the command line, including when PC Rest is closed.

~~~cmd
PCRest.exe -execute game-profile "Q2PRO-X"
~~~

On the **Games** tab, select the profile and click **Desktop shortcut**. PC Rest fills in its executable path and the profile name. Hover over the button to see the command for that profile. To launch from a game server browser, point it to PCRest.exe and paste the text from **Arguments** into its launch arguments. Click **Copy** to copy that text to the clipboard. Names are case-insensitive. After renaming a profile, recreate its name-based shortcut.

Open **Games**, select a monitor, choose its launch and return modes, then enter or browse for the application EXE. New profiles start with the current Windows primary monitor. PC Rest verifies the requested mode before launching and restores the selected return mode when the application and its children exit. For games that use an external client, select the game executable. Create as many profiles as needed, each with its own keyboard or controller binding and optional desktop shortcut.

**1.8.2** fixes physical monitor lookup through Windows DDC/CI. When an older version cached only driver modes for an LG 39GX950B on this path, PC Rest retries hardware discovery once on selection. Open **Games → Manual switching** and choose **Dual Modes · monitor**. If the panel reports both formats, you can select Full width and 16:9 at the same 165 Hz. If the monitor source is missing, click **Refresh** and check **Settings → Diagnostics → Query monitor**.

Choose a **Mode source** for each game profile and independently for manual switching. **Dual Modes · monitor** is the default when PC Rest recognizes the monitor protocol and reads its formats. On the LG UltraGear 39GX950B it controls the 165/330 Hz hardware formats over the video cable. **Windows · driver** lists resolutions and their available refresh rates, then applies and verifies your selections through Windows. PC Rest selects the driver automatically when direct control is unavailable.

For an independent hotkey, open **Games → Manual switching**, choose a monitor and two different formats, assign a binding and save. This toggles the formats from the tray or during a game without an application profile.

Open **Computer → Pause automatic sleep**. Toggle the pause in the window, from the tray, or with a keyboard or gamepad shortcut. Starting with 1.8.1, PC Rest saves your choice in the registry or INI and resumes the pause after restarting, updating or waking. Enable Windows startup separately if you want PC Rest to run at sign-in. PC Rest releases the power request on exit and during sleep. The request repeats every 60 seconds by default. The OLED black screen remains available.

PC Rest temporarily pauses the regular screen saver for the current Windows session and restores it when the pause ends. Its saved settings and timeout are preserved. The window shows when a password-protected screen saver or an organization’s policy applies. Windows continues to enforce session locking.

In **1.6.1**, go to **Settings → Settings storage** to choose the Windows registry or an **INI next to PCRest.exe**. When switching, **Yes** copies the current preferences into the destination, **No** loads its own profile or defaults, and **Cancel** keeps the current mode. On the first regular launch, PC Rest imports the previous JSON profile into the current user's registry.

To move a portable copy, put **PCRest.exe** and **PCRest.ini** together in a writable folder. An empty **PCRest.ini** next to the executable starts a fresh portable profile. Switching back to the registry keeps the inactive file as **PCRest.ini.bak**. Mappings, presets and application core rules travel with the profile. Windows settings such as login startup remain specific to the PC. The **Project on GitHub** button is in **Settings**.

In **1.6**, open **Mappings** to save up to ten separate rules. Name the rule, record a keyboard key, keyboard shortcut or controller chord as the trigger, then use the keyboard to record the keys to send. For example, map `D-pad ← + PS` to `Ctrl+O` for an overlay configured to use that hotkey. Save the rule. It fires once per press, including from the tray. Several triggers can send the same output. Clear **Rule enabled** and save to temporarily release the trigger.

In **1.52**, open **Computer → Application cores**. Add application EXEs and select the physical cores to exclude. **Scan WHEA log** reads retained processor events 18 and 19 for local TLB, cache and internal parity errors. Rows show total reports, reports in the last 30 days and the latest date. **Select suggested cores** adds cores with recent reports to the draft. **Apply** enables the rule. WHEA identifies candidates for investigation and cannot by itself establish CPU degradation.

PC Rest matches the full executable path in your Windows session, checks running processes immediately and checks new launches every three seconds while running, including in the tray. On full exit, existing process affinities stay in effect. Monitoring resumes when PC Rest next starts. **Restore previous settings** disables the rule and restores affinity for running processes. Windows and drivers keep their own scheduling. One processor group with up to 64 logical CPUs is supported.

Child processes can inherit the selected executable's affinity. If a child still avoids those cores after you restore the rule, relaunch it from a parent with its original affinity. [Affinity inheritance in Windows](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-setprocessaffinitymask#remarks)

In version 1.51, open **Computer → CPU limit** to enter a maximum performance percentage or frequency in MHz. **Until manually restored** keeps the limit in the current Windows power plan across app exits and reboots. **Restore previous settings** restores the original AC and battery values even after you edit the limit. For a timed limit, enter the number of minutes. The timer runs in the tray and ends early when you fully exit PC Rest. A keyboard or gamepad shortcut toggles the last applied profile. Windows exposes these limits through its [processor performance](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-maxperformance) and [frequency](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-maxfrequency) settings.

In version 1.5, open **Displays → Display output** to see how many screens are connected, their names and whether each is in use. Select your TV and assign, for example, `Back + A`, then select your PC monitor and assign `Back + Y`. Each shortcut puts the desktop on its screen only. **Cycle through screens** accepts a single shortcut and follows the order of connected screens in the list. When several are in use, it starts with the first. A disconnected screen with a saved shortcut remains listed and is skipped when cycling.

Under **Gamepads → Gamepad as mouse**, assign a shortcut to toggle pointer control. Move the right stick to point, use RT/R2 for left click or drag and LT/L2 for right click. When a trigger belongs to a chord, tapping the trigger alone clicks and pressing the complete chord runs the shortcut. A drag keeps control until the trigger is released. Single-trigger shortcuts work with mouse mode off, and the mouse mode toggle itself works in either mode. XInput, DualShock 4 and DualSense are supported.

In **Settings**, choose how often to check GitHub for stable releases. Checks run hourly, every 12 hours or daily (the default). In 1.8.1, **Update automatically** controls installation. When enabled, updates work with Settings open and automatic sleep paused. Save any edits and let active presets finish. PC Rest verifies the file and restarts in the tray.

When automatic installation is off, PC Rest shows the release notes. Choose **Update** or **Remind me later**. Closing this window also postpones the reminder for that version by the selected interval. **Check for updates** lets you review it sooner.

Open **Screen saver** to enable the Windows screen saver and set its idle timeout in minutes or h:mm:ss. **Black screen** covers all displays in black and hides the pointer. Activate it from the tab, a shortcut, or a preset. Press the shortcut again, press Esc, or click to return.

PC Rest controls display power and HDR, puts the PC into Windows sleep, and disconnects recognized Bluetooth Classic gamepads. Combine actions into up to 10 named presets with optional hotkeys or run them from the tray menu. It keeps your existing DisplayRest settings. English and Russian are available. [Windows x64 releases](https://github.com/Quake-Journey/DisplayRest/releases).

Any action or preset can use a keyboard shortcut or buttons from one gamepad. Select **Assign**, hold the buttons together, then release. For example, assign `D-pad ↓ + Start` (`Options` on PlayStation controllers) to **Disconnect gamepads**. Gamepad shortcuts work from the tray and are checked for duplicates within PC Rest. Other apps can still receive the same controller input.
