# Wander — список

Сессия папки и посадка строк, выделение и каретка, буфер обмена, drag &
drop, слежение за папкой, поиск и фильтры, галерея и оценки. Окно, панели
и вью — WINDOW; операции над выделенным — FILEOPS; поведение — DONE
«Список файлов», «Список обновляется сам», «Буфер обмена — общий с
системой», «Drag & drop», «Поиск», «Галерея и оценки».

Правки (пины — книга, ключи, следование):
- хочу правило пина (поставить, снять, следование, корзина, чистка) →
  `Core/Pins/PinBook`, тест `PinBookTests`;
- хочу ключ хранения или снимок томов → `Core/Pins/PinKeys`; серийник —
  `VolumeInfo.Serial` из `WindowsVolumeInfo`; снимок —
  `MainViewModel.RefreshPinVolumesAsync`;
- хочу формат или запись `pins.json` → `Platform.Windows/Persistence/JsonPinStore`
  (`CurrentVersion`), флаг `_pinsDirty` в `MainViewModel.WriteStateNow`;
- хочу, чтобы пин шёл за новой операцией → `PathHolder.Pins` в
  `FollowRelocated`, а мимо него — `MainViewModel.FollowPins`; удаление —
  `DropOrHidePins`, чистка — `SweepPins` из `RefreshFolderAsync`.

Правки (сессия, переименование):
- хочу, чтобы своя операция с именами держала сторожа и чистку пинов →
  `_renamesInFlight` в `MainViewModel` (`Rename`, `BatchRename`,
  `RenameFolderAsync`); читают `OnWatchTick`, `SweepPins`;
- хочу память мест за перенесённой папкой → `FolderSession.RewriteMemory`,
  тест `FolderSessionTests`; сбой листинга — общий `catch`
  `MainViewModel.RefreshFolderAsync`.

Правки (поиск в архиве):
- хочу, чтобы поиск стартовал в другом месте или с текстом → ворота
  `ContentSearchController.RunNow` (`zipByName`);
- хочу другой ответ изнутри архива → `ContentSearchService.RunInArchive`,
  тест `ContentSearchServiceTests` «Inside a zip»; строки —
  `ZipCatalog.Under`, какие архивы — `ZipCatalog.Reads`;
- хочу, чтобы строка выдачи в архиве пережила обновление →
  `SearchResultsController.PruneMissingAsync`; её меню —
  `ContextMenuBuilder.BuildInsideArchive`.

Правки (пины — строка, клавиша, фильтр):
- хочу правило клавиши над несколькими → `Core/Pins/PinToggle`, тест
  `PinToggleTests`; цели и где пин можно ставить —
  `MainViewModel.TogglePins`, `CanPinHere`;
- хочу пин на новой строке или в новом месте показа → `PinBook.Mark` из
  `MainViewModel.MarkPins` (`PublishRows`, `LandResults`); подмена после
  правки книги — `ShowPins`;
- хочу другую клавишу или умолчание → `Core/Pins/PinHotkey`,
  `AppSettings.PinKey`, привязка к `Key` — `MainViewModel.IsPinKey`;
  ловят `FileListView.List_PreviewKeyDown`, `MainWindow.OnPreviewKeyDown`
  (панель просмотра → `PreviewController.PinRequested`),
  `FullscreenWindow.OnPreviewKeyDown`;
- хочу другой вид значка → `PinShape` и `PinGlyph` в
  `Resources/Controls.xaml`, кисти `PinMark`, `PinMarkHover` (обе
  темы), `BadgePin` (`Palette.xaml`); место — `PinColumn`, бейджи
  `GalleryRatingBadge`, `IconsRatingBadge` в `FileListView.xaml`, полоса
  картинки в `PreviewPane.xaml`;
- хочу другое слово → `PinSet`, `PinRemove`, `PinsOnlyHint`,
  `StatusPin*`, `SettingsPinKey*`, `HotkeyPin`, `MenuCmdSelectPinned` в
  обоих resx;
- хочу фильтр иначе → `RatingFilter.Pins` (предикат — `Matches`, память —
  `FolderPlace.FilterPins`); кнопка — `PinsOnlyButton` в
  `FileListView.xaml`, её видимость — `MainViewModel.HasPinButton`, сам
  выключается — `UpdatePinCount`;
- хочу «Выделить пины» в другом месте → `MenuCommandId.SelectPinned` в
  `ContextMenuBuilder.BuildBackground` (`ContextMenuTarget.HasPins`),
  исполняет `FileListView.SelectPinned`.

Правки (пины — плашка, список пинов):
- хочу, что прячет «только пины» → `RatingFilter.Keeps` (папки — только с
  пином), тесты `RatingFilterTests`, `SearchControllerTests`; сочетание
  `Shift`+клавиша — `MainViewModel.IsPinsOnlyKey`, ловит
  `FileListView.List_PreviewKeyDown`;
- хочу дерево плашки иначе → `Core/Pins/PinTree`, тест `PinTreeTests`;
  плашка — `ViewModels/PinsPanelViewModel`, `MainViewModel.ShowPinTree`,
  проверка папок — `CheckPinFoldersAsync`;
- хочу место пинов иначе → путь — `Core/Pins/PinsPlace`
  (`ShellPaths.Pins`), тест `PinsPlaceTests`; строки — `PinnedPaths`,
  `ReadPinRows`, `ForgetGonePins`, ветка `pinned` в
  `MainViewModel.RefreshShellAsync`; перечитывается из `ShowPins`;
  крошки — `NavigationController.RebuildBreadcrumbs`, имя —
  `WindowsShellNamespace.GetDisplayName`; что можно со строками —
  `RowsAreFiles`, `PlaceOf`; колонка «Папка» — `ShowsLocations`; меню
  «Перейти к расположению» — `ContextMenuTarget.IsPinsPlace`; вид и
  порядок — одна запись `FolderBookKey`.

## Сессия папки — `Wander.Core/Listing/`

Машина **решений** без ввода-вывода (O11): факты на входе («навигация в
X», «листинг эпохи N долетел», «сторож заметил»), решения на выходе
(«опубликовать», «выделить», «перечитать»); диск, потоки, `Dispatcher`,
таймеры и коллекции — в `MainViewModel`. Новая папка заезжает одним
уведомлением (`BulkObservableCollection.ReplaceAll`); строки покидаемой
папки при прибытии убирает `MainViewModel.RefreshFolderAsync` ниже ввода
(`Dispatcher.Yield(Background)`, `SetSource` пустым), и не убирает, если
листинг к тому времени уже пришёл: тогда посадка меняет строки одной
заменой. Сбой листинга («папки нет» и любой другой) кладёт пустой
источник тем же `SetSource`: иначе фильтр возвращал строки прошлой папки
под новый адрес. Своё переименование — одиночное, групповое, папки в
панели — на время `RenameMany` держит тик сторожа и чистку пинов
(`_renamesInFlight`): листинг посреди пачки снимал пины или вёл их на
чужой файл.

- **`FolderSession`** — `BeginListing` выдаёт эпоху и «прибытие /
  перечитывание»; `IsCurrent(epoch)` — единственный вопрос «мой ли ответ»
  (листинг, проход оценок, публикация). `OnNavigating` запоминает
  покидаемую папку — место (`ListPlace`) и фильтр по оценкам
  (`FolderPlace`, LRU 64), — гасит обогнанное намерение, планирует
  умолчание: подъём — покинутая (с `RestoresPlace` — и верх, как
  оставили); иначе память — с `RestoresPlace` место целиком (без
  клавиатуры), и щелчку по строке панели (`SelectFolderItself`) оно тоже
  ставится; без — файл в видимость, без намерения. Фильтр папки —
  `FilterFor` → `SearchController.Reset(filter)`: ставится без прохода,
  первым его применяет листинг новой папки. `DecideArrival` —
  единственное потребление намерения. `SetArrivalHere` — намерение
  операции (вставка — вставленное, с клавиатурой) только для папки на
  экране. `RewriteMemory` — папка перенесена Wander'ом; место, помнившееся
  под новым именем (той папки уже нет), уходит — имя в порядке мест одно.
  `DecideWatchTick`
  поверх `FolderChanges`: стоп / подождать / перечитать (с парами
  переименований) / перечитать строки; идемпотентен.
- **`ListingDiff`** — «текущие строки + свежий листинг → план»
  (`RemoveAt` / `Insert` / `Move` / `Replace` / пересобрать).
  Неизменённая строка не теряет контейнер. Двигаются только строки вне
  наибольшей возрастающей подпоследовательности: уехавший по дате снимок —
  один `Move`. Пересборка (`Reset`, прокрутка в начало) — когда общего
  нет, в своём порядке меньше половины общих или правок больше 256.
- **`CurrentRowFallback`** — выделенный файл ушёл (`Del`, удалён снаружи,
  перенесён, спрятан): текущим становится следующий уцелевший, иначе
  предыдущий — **выделен**, каретка и клавиатура на нём, без прокрутки
  [решения 2026-09-21 и 2026-09-22: одно правило на все причины; рамка
  без выделения, как в Проводнике, оставила бы панель просмотра пустой].
  Спрашивает `ListingArrival`; `Del` задаёт его заранее
  (`NextAfterRemoval`).
- **`ArrivalIntent`** — одно отложенное намерение «что выделить, когда
  долетит»: установка заменяет, применение одно.
- **Выделенный файл не уходит с экрана сам** (решение человека
  2026-09-28, `Listing/RowFollowing`, тест): главная строка, стоявшая на
  экране, после посадки — **на том же месте**, что бы ни пришло вокруг:
  сторож, `F5`, операция, фильтр, порядок, переименование снаружи,
  проход оценок, выдача поиска и возврат из неё. Строку, от которой
  отмотали, посадка не возвращает — кроме тех, что свою строку показывают
  (`ListLanding.Scroll`: намерение, `Rearranged`, `ResultsLeft`). Список в
  самом начале там и остаётся, пока строка на экране; перед сменой,
  сделанной пользователем, это отступает. Новая посадка — только через
  модель окна (`LandRows`, `LandResults`); проверка — сценарий `follow-row`.
  Три звена:
  - `ListingArrival` отдаёт `ListLanding.Held` — чьё место держит главная,
    путём **до** посадки (своё, прежнее имя при переименовании, или
    ушедшей строки, чьим преемником стала); другая по намерению, другой
    папки, передача соседке — `null`;
  - `FileListView` до посадки (`MainViewModel.RowsLanding`) снимает
    `RowStand` (путь, расстояние от верха, в начале ли), после —
    `RowFollowing.Decide` → `Hold` / `Reveal` / ничего; посадка до
    раскладки прошлой берёт место из `_asked`;
  - без промежуточного кадра: плитки — в следующем измерении
    (`VirtualizingWrapPanel.ShowOnNextMeasure`, `TileLayout.Hold`),
    таблица — `ScrollToVerticalOffset`.

  `Rearranged` — фильтр по имени, звёздам, меткам (сеттеры
  `SearchController`) или порядок (`SetSource(…, rearranged)` из
  `Refresh(rearranged)`; просьба живёт до первой посадки —
  `MainViewModel._reordering`); первая проекция приходит с флагом в
  `FilteredChanged`. Выдача поиска садится через модель (`LandResults`,
  `ListingReason.Results`: выделенная, попавшая в выдачу, остаётся, не
  попавшая — без преемника; подгрузки и пересортировка — `ListingDiff`,
  «папка ↔ выдача» — целиком). Вид, выходящий на экран, приводится к
  выделению (`ApplyViewAttachment`).
- **Место прошлого сеанса** — `ArrivalIntent.Place`: файл, строки вокруг
  (`StoodAmong`) и строка для верха (`Top`); ставится в
  `OpenStartFolderAsync`, если открылась та же папка. `DecideArrival`:
  файл есть — он; нет — `CurrentRowFallback` по `StoodAmong`; нет и
  соседей — ничего, `Top` не применяется. `Top` идёт `ArrivalDecision` →
  `ListLanding` → `ApplyListSelection`; вид ставит строку первой на
  приоритете `Loaded` (до раскладки смещение прижалось бы к пустому
  списку) — таблице индекс, плиткам `VirtualizingWrapPanel.ShowFromTop`, —
  затем выделенную в видимость. Клавиатуру место берёт с собой
  (`TakeFocus`). Без места старт ставит `ArrivalIntent.Rows` без строк с
  `TakeFocus`: `KeyboardRules.Landed` без каретки при клавиатуре на окне —
  `FocusZone(FileList)`; пустая папка намерение не тратит. Пишется в
  `WriteStateNow` (`CurrentPlace`: не для выдачи и не пока листинг другой
  папки); верх отдаёт `MainViewModel.ListTopRow` ←
  `FileListView.FirstRowOnScreen`; `FlushState` при закрытии пишет, если
  место сдвинулось (`ListPlace.SameAs`).
- **Место каждой папки** (`AppSettings.RememberFolderPlace`,
  `RememberFolderFilter` → `FolderSession.RestoresPlace` /
  `RestoresFilter`) — та же механика при каждом возврате. Место покидаемой
  снимает `MainViewModel.LeavingPlace` (строки ещё той папки; не для
  выдачи); `FolderSession.Places` пишется в `WriteStateNow` вместе с
  текущей папкой, пока включён хоть один флажок, читается `LoadPlaces` до
  первой навигации.
- **Имя показывается с видимыми знаками направления** (аудит 2026-11-18,
  В11): `U+202A`–`U+202E`, `U+2066`–`U+2069`, `U+200E`, `U+200F` в имени —
  `[U+202E]` (`Core/FileSystem/NameShown`, тест): `invoice[U+202E]fdp.exe` не
  выдаёт себя за `.pdf`. Строки всех видов и подсказки — `FileSystemEntry.ShownName`;
  панели — `TreeNodeViewModel.ShownName` (заголовок своей закладки — как
  введён); крошки, заголовок окна, статус (`MainViewModel.Say`), вопрос
  удаления, окно конфликтов, заголовки панели просмотра, призрак
  перетаскивания. Поле
  переименования и адреса, сортировка, поиск, операции — настоящее имя.

Инварианты — `FolderSessionTests` / `ListingDiffTests` / `ListRulesTests`.
У VM осознанно: правило спиннера (тайминг вокруг `Task.WhenAny`),
восстановление статуса операции поверх «N элементов».

## Выделение, буфер, фильтр

- **`SelectionController`** (App) — отложенный клик: оба смысла нажатия
  на строку (схлопывание мультивыбора и `Ctrl`-переключение) применяются
  на отпускании, начавшееся перетаскивание их отменяет — drag везёт всё
  выделение. Исключение — `Ctrl` по невыделенной строке при старте
  перетаскивания: она добавляется.
- **`RubberBandController`** (App) — адорнер, захват мыши, пересечение с
  контейнерами; только с пустого места (`ListVisuals.IsChrome`). Нажатие
  взводит (`Arm`), прямоугольник — на системном пороге перетаскивания
  (`Begin`), иначе клик в зазор между плитками ловил обоих соседей. У края
  прокрутка по `EdgeScroll`, угол привязан к содержимому. Мышь захватывает
  `ScrollViewer` списка, не сам список: `ListBox` с захватом крутит свой
  таймер `DoAutoScroll` и за левым или правым краем водил фокус по
  ячейкам (2026-10-22). Рисуется рамка только над строками
  (`ScrollContentPresenter`), выделяет — во всю длину.
- **Каретка** — `ListState.Caret` модели (`MainViewModel.CaretPath` —
  проекция): от неё пойдёт следующая стрелка; рамка — `CaretRowConverter`,
  кисть `RowCaretBorder`, триггер последним. Путь, не строка: строки
  заменяются на каждом перечитывании. Сообщает список (`ListCaretMoved`,
  отчёт о выделении); читают `TryEnterList` и `CaretIndex`.
- **Вырезанные строки** гаснут по `MainViewModel.CutPaths` +
  `CutRowConverter` — без флага на записи, иначе `Ctrl+X` пересобирал бы
  строки.
- **`EntryVisibility`** (Core) — `ShowHidden` / `ShowSystem` /
  `HideSystemRootFolders` одним значением для списка и дерева, в фон —
  снимком. `SystemRootFolders` — отдельно от `SystemPathGuard`: тот
  запрещает менять, этот решает показывать. `ServiceFiles` — `desktop.ini`,
  `Thumbs.db`, `ehthumbs*.db`, `.DS_Store`, `._*` и папка `__MACOSX` в
  любой папке, той же галочкой; служебное по имени без скрытых не видно
  при любых атрибутах (`desktop.ini` от установщика их не несёт). Архив и
  телефон — тем же `Allows`, в списке и в дереве.
- **`ClipboardController`** (Core) — пути + copy / move; хранит пути, не
  содержимое.
- **`ListVisuals.Ancestors`** (App) — единственный путь вверх от
  `e.OriginalSource`: у `Run` `VisualTreeHelper.GetParent` **бросает**;
  текстовые элементы шагают по логическому дереву.
- **`TypeAheadController`** (Core) — префикс, таймаут 1 с, «та же буква
  перебирает»; часы подставляются.
- **`SearchController`** (Core) — живой фильтр: `SetSource` — снимок после
  hidden / system, проекция на фоне с отменой на каждое нажатие,
  `FilteredChanged`; в Core — гонки «печатаю + Refresh» в VM были
  источником багов.

### Размер папок

`Listing/FolderSizes` (Core, тест) + ячейка `Controls/EntrySizeText`. Ответ
идёт в текст ячейки, не в строку: замена строки — её пересборка, а
«список не дёргается». Ячейка просит (`Want`), только пока на экране: папка
на пять тысяч подпапок стоит экран. Обходов два сразу, последняя просьба
первой — экран после прокрутки не ждёт. Найденное живёт до конца сеанса и
видно сразу при возврате; за заход папка обходится раз, число меняется на
месте. Заново: `F5` (`AskAgain`), конец операции — папки на её пути и выше
(`AskAgainFor`, из `RefreshPanelsAfter`). Уход из папки и извлечение тома
обрывают обход (`Leave`): обход держит каталог. Не обходятся сеть, архивы,
устройства (`CanWeighFolder`); нечитаемая папка — пусто, не «0 байт»
(`FolderStats.IsUnreadable`). Настройка `ShowFolderSizes` — из-за цены на
медленном диске.

**Сортировка по размеру** — единственное, для чего размер попадает в строку
(`FileSystemEntry.ContentSize`, `SizedListing`): обходятся все папки
(`WeighForOrder`), известное ставится при посадке (`OrderedByFolderSizes`),
остальное — одной посадкой, когда обход кончился (`Drained`); не под
открытым редактором имени.

### Системный буфер обмена

```
Ctrl+C/X → ClipboardController ─┬→ модель в памяти (Paste читает её)
                                └→ ISystemClipboard.SetFiles → Explorer видит
Window.Activated → SyncFromSystem → ISystemClipboard.GetFiles → модель ← Explorer
```

Модель в памяти: буфер эксклюзивен и межпроцессен, а
`CommandManager.RequerySuggested` дёргает `CanExecute` десятки раз в
секунду. Чтение по `Activated`, не `WM_CLIPBOARDUPDATE`: чтобы вставить,
окно всё равно активируют. Прочитанное побеждает; запись при занятом
буфере остаётся внутри. `WindowsClipboard` — свой Win32, не
`System.Windows.Clipboard` (Platform не тянет WPF); формат — `CF_HDROP` +
`Preferred DropEffect` («вырезано» — **бит** `DROPEFFECT_MOVE`, пишут
`COPY|LINK`); владелец — `GetActiveWindow()` (`OpenClipboard(NULL)` +
`EmptyClipboard` ломает `SetClipboardData`). Вырезал у нас, вставил в
Проводнике — перемещение не наше, в undo нет.

Текст и картинка: `GetFiles` только отмечает флаги (`ClipboardFiles`),
байты — в момент вставки: `GetText`, `GetImagePng` (`PNG` как есть, иначе
`CF_DIB` → `DibFile.ToBmp` (Core, тест) → PNG WinRT-кодером на пуле).
`ClipboardPaste.Choose` (Core) — один вид: файлы → текст → картинка; файлы
не с диска — ничего. Пишет `FileOperationService.CreateFile`: гард, лог,
undo в корзину, ничего не заменяет (`IFileSystem.WriteNew`, имя —
`UniqueNames`).

Снимок (`Ctrl+C` на открытой картинке, PREVIEW «Конвейер»):
`ISystemClipboard.SetPicture` — одно открытие: `CF_DIB`, `PNG`, файл
(`CF_HDROP` + DropEffect или свой формат). Wander вставляет файл
(`ClipboardController.CopyPicture` держит путь).

### Drag & drop

Приём — `DropTargetController` (список и панели), отдача —
`DragPreview/OutgoingDrag` (список и дерево; `FileDrop`). Плашка: иконка
+ `+N`, действие, цель, DPI; при `Effects=None` без причины скрыта,
причина — только когда целились в папку. Садится справа-снизу от курсора
и переворачивается у края (`WindowPlacement.BesideCursor`). Вне своих окон
(`WindowFromPoint` → наш ли процесс) — только «что в руках». Подсветка
цели — adorner, у строки панели — строка.

- **Вглубь, не отпуская** — `Core/Layout/DragHover`, `EdgeScroll` (тесты,
  часы подставлены), таймер удерживаемого drag (40 мс) — в
  `DropTargetController`. У края — прокрутка (зона 24 px, до 1500 px/с,
  квадратично); над папкой после задержки (панель — 2 × `MouseHoverTime`,
  список — 3 ×) — `HoverOpened`: раскрыть строку панели (`ChevronToggled`)
  или войти в папку списка — последнее только с
  `AppSettings.DragHoverEntersFolders` (по умолчанию выключено,
  2026-10-07); не для архива, корзины и перетаскиваемой папки с
  потомками; отката нет.
- **Правая кнопка**: `DropTargetController` запоминает
  `DragDropKeyStates.RightMouseButton` из `DragOver` (к `Drop` кнопка
  отпущена); `Execute` отдаёт план в `offerMenu`, меню — после возврата
  `DoDragDrop`. Меню — `Core/Menu/DropMenuBuilder` (тест): действия,
  применимые ко всем брошенным, над первичными файлами
  (`GroupPathsWithCompanions`, `Primary`: иначе один `.xmp` среди
  брошенного выключал бы действия над картинками), выход — в папку броска
  (`MainViewModel.RunActionOnDropped`).
- **Спутники наружу** (2026-10-09): в `CF_HDROP` — только выделенное;
  спутники — в `CFSTR_SHELLIDLIST` того же шеллового объекта
  (`ShellDataObject.Create(…, fileList)` → `NarrowedFileDrop`). Приёмник
  оболочки (Explorer) берёт список id первым — спутники едут; читающий
  только имена (редактор, браузер) видит `icon.png` без `.meta`. Свой
  приёмник спутников в payload не ждёт — `GroupPathsWithCompanions` с
  диска. Без спутников — прежний `DataObject(FileDrop)`. Буфер (`Ctrl+C`)
  — полный `HDROP` (BACKLOG, «Файлы-спутники»).

### Слежение за папкой

`IDirectoryWatcher` / `WindowsDirectoryWatcher` (`FileSystemWatcher`) за
открытой папкой; shell-namespace — нет. Пачки с фона → повторяющийся
`DispatcherTimer` 500 мс (перезапускаемый при непрерывном потоке не
сработал бы) → `FolderSession.DecideWatchTick`; холостой тик гасит
таймер. Правится имя, своё переименование не приземлилось или идёт своя
операция — `Hold`. Ошибка вотчера (переполнение) = изменение, вотчер
переподнимается. Переименование — парой (`DirectoryChange.OldPath`) →
`FolderChanges.Renames`, выделение идёт за новым именем.

**Чужие изменения** (аудит 2026-11-18, П2): `FolderSession` помнит папку
с `BeginListing`, не с посадки; `NoteChange` отбрасывает изменение, чей
родитель — не она (событие прошлой папки, долетевшее после
перенацеливания сторожа); `DirectoryChange.Unknown` (путь пуст) проходит
всегда. `BeginListing` в другую папку чистит накопленное и его
переименования, перечитывание той же — нет; `RewriteMemory` ведёт и эту
папку. Сбой обогнанного листинга (`NoteListingGone(epoch)` — «мимо»)
сессию и экран не трогает (П1). `RefreshRows` перечитывает и сам файл:
размер, дата, атрибуты — с диска, остальное — от строки
(`FileSystemEntry.Restated`); эпоху даёт вызывающий (П3).

**Миниатюра не переживает свой файл** (кэш ключуется путём, а файл под
путём могли заменить): решение тика несёт `Stale` (←
`FolderChanges.ChangedPaths`, **включая** структурные); `MainViewModel`
чистит `IIconProvider.Forget` + `IconImageCache`, `AsyncIcon`
перерисовывается (статическое событие, подписка `Loaded`–`Unloaded`);
публикация листинга сверяет `ForgetIfChanged(path, FileStamp)` — mtime и
размер против закэшированной картинки, без диска: ловит правку, пока
папка не была открыта. `FileStamp` (`Core/Icons`) одинаково читают
листинг и провайдер. Папка — тоже (2026-11-06): штамп — её mtime без
размера, как в её строке; двигают его добавление, удаление и
переименование внутри, правка файла — нет: правку выбранного в картинку
папки файла ловит ключ диска (WINDOW, «Значки и миниатюры»), память — до
вытеснения. Перерисовка (`Invalidate`, `DropStale`) держит старую
картинку на экране до прихода новой — без пустого кадра.

## Поиск

```
Маска, тип ─┬ shallow → SearchController (Core): проекция снапшота, на каждую букву
            └ подпапки → ContentSearchController (App), по таймеру
Текст ────────────────→   └ ContentSearchService (Core): обход + IContentExtractor
```

Граница — `ContentSearchController.IsDeep`: есть текст; тогда живой
фильтр снимается и поле становится запросом. **Навигация сбрасывает
поиск** (`Reset`): текст, тип, галку бинарей — она в окне, а флаг в
закрытом окне менял найденное, ничего не объясняя; поэтому она не в
`state.json`. **Подпапки — один флаг** (`SearchSubfolders`): кнопка у
поля и галка окна; на экране, поэтому переживает навигацию и сеанс
(`SessionState.SearchSubfolders`), по умолчанию включён.

- **Быстрый фильтр не кончается на текущей папке**: `SearchController`
  сужает листинг в памяти; при включённых подпапках
  `ContentSearchController` через 400 мс и от 2 символов
  (`MinAutoRunLength`; с типом — с первого) запускает `ContentSearchService` (`IsFilterPass`),
  **засеянный** найденным (не мигает), повторы — по
  `SearchResultsController._seen`, `HereFirst` держит найденное здесь
  выше. Окно ходит тем же путём. Текст (`маска:текст`) ищется там же, где
  велит флаг, без засева.
- **В архиве — имя и тип, только zip** (решения человека 2026-12-27:
  [сначала стоя внутри архива], [пока без содержимого]). Корень в
  архиве (`archiveOf` — `Archives.Of`) — не обход, а один проход по
  каталогу: `ContentSearchService.RunInArchive` читает `ZipCatalog` и
  берёт `Under` (всё под папкой) либо `List` (уровень); пути строк те же,
  что даёт шелл, — засев и найденное не двоятся. Папка, скрытая
  настройками (`__MACOSX`), уносит своё содержимое. Текст, 7z / rar / tar
  и zip с нечитаемыми именами (`ZipCatalog.NamesRead`) — не запускаются
  (`RunNow`, `zipByName`) либо пусты: шелл отдаёт уровень за вызов, ~4,5 мс
  на файл в любом формате — 10 000 файлов за 45–50 с против 30–120 мс
  каталога (стенд). Каталог читается на каждый проход. Запреты — по месту
  (`CurrentArchive`), меню — архивное плюс «Перейти к расположению».
- **Тип — `/слово`** в половине имени (`маска /тип:текст`; косая черта
  запрещена в именах): `SearchExpression.SplitType`, `TypeFilter`. У группы
  ключевое слово (`img raw vid aud txt doc zip dir`) и имя на языке
  интерфейса; слово читается по началу любого из двух (решение человека
  2026-10-14). Не начало ничего — не проходит ничего: поле говорит, чем
  отфильтровано, и `/xyz` над всей папкой было бы неправдой. Группы —
  `FileTypeGroups` действий. Живой фильтр берёт имя и тип одним вызовом
  (`SearchController.Filter`): по очереди первый публиковал папку
  целиком. Список под полем (`TypePopup`) — где слово и что дописать,
  `TypeSpan` / `WithType` (Core).
- **Бросок на выдачу** (2026-10-30): пустое место и строка-файл не
  принимают (`DropTargetController`, `listIsNoFolder`) — корень поиска не то,
  что на экране, и файл случайным движением уезжал в него; строка-папка
  принимает.
- **Параметры съёмки** (PLAN S2) — `f/2.8`, `iso800`, `50mm`, `1/250`,
  сравнения и диапазоны в половине имени. `ShotQuery` (Core, тест)
  вынимает слова-параметры до `SplitType`; `/` в слове, читающемся
  параметром, — не тип (`SearchExpression.TypeSlash`); кавычки возвращают
  слово имени. `ContentSearchController.Shot` → `ShotFilter` в живом
  фильтре: если хоть один файл папки говорит, как снят (`ShotFacts` с
  пула через `ShotFactsCache` — путь + размер + mtime; `Replace` судит
  только по прочитанному, `TryKnown`, непрочитанное — полный проход на
  пуле), — по условиям,
  папки и файлы без данных мимо, `IsShotApplied` зажигает фотоаппарат у
  поля; иначе слова — имя. Сравнение с допуском записи камер. Обход
  подпапок с параметрами не идёт — нужен кэш EXIF. Отклонены (разбор
  2026-10-15 по Everything, AQS, Lightroom, Bridge, darktable, Photo
  Mechanic, Capture One): ключ за разделителем (`-iso>800` — `-` в именах
  частый) и фасеты в полосе фильтра; объектив и камера — BACKLOG.
- **Два критерия через «И»**: маска — ворота, отвергнутый файл не
  открывается. Галки «в содержимом» нет — её роль играет наличие текста.
- **`NameFilter`** — подстрока; `*` / `?` → шаблон на всё имя; части через
  `;` (как в Everything). Сопоставление руками, без регулярок (на каждую
  букву; одна точка возврата), разбор один раз на запрос.
- **`IContentExtractor`** — три несовместимых ответа: байты для декода,
  zip с XML, COM-фильтр Windows (в Core жить не может). Порядок в
  `PlatformBootstrapper` — часть контракта: `ZipDocumentExtractor`
  (`.docx .xlsx .pptx .epub .odt .ods .odp`, zip + `XmlReader`),
  `FilterTextExtractor` (Platform, `.doc .rtf .pdf .chm .msg .mht …`),
  `PlainTextExtractor` последним (`TextProbe` по 8 КБ + `EncodingProbe` —
  расширения врут: `.asset` бывает YAML и бинарём). **Провал специфичного
  заканчивает файл** («не удалось прочитать»; иначе `.pdf` без обработчика
  находил слово в `%PDF-1.4`). Экстракторы не бросают — `null`;
  `IsExpensive` — что кэшировать и считать непрочитанным.
- **Почему `IFilter`**: `.doc` — OLE с piece table, свой читатель — хвост
  ошибок; `OffFilt.dll` есть в Windows с 7. `IFilter::Init` без
  `APPLY_INDEX_ATTRIBUTES` отдаёт **пустой документ**; value-чанки
  отбрасываются. Список форматов именованный: реестровый фильтр текста
  декодирует системной кодовой страницей. «Фильтра нет» на расширение
  (`_withoutFilter`) — только по ответам `LoadIFilter` `E_FAIL` и
  `REGDB_E_CLASSNOTREG`; `FILTER_E_UNKNOWNFORMAT`, `STG_E_SHAREVIOLATION`,
  `STG_E_DOCFILECORRUPT` — про один файл.
- **`BinaryTextSearch`** — отдельный режим: бинари по умолчанию вне (как
  `grep`, `ripgrep`, VS Code); по галке побайтово, **только ASCII**
  (`Supports`); ответ «да / нет».
- **`ExtractedTextCache`** — LRU «путь + размер + mtime», 32 МБ в
  символах, только дорогие форматы. Индекс — REJECTED. Пределы: 32 МБ на
  файл, глубина 64 + посещённые, 5000 результатов.
- **Запуск сам.** `ContentSearchController` получает корень и видимость
  колбэками. Пауза 400 мс; у поиска с текстом порога длины нет (три символа давали
  необъяснимую тишину на `:no`); переключатель и `Enter` — сразу.
  `SearchState` (не запускался / ждёт / идёт / готово / остановлен) ведёт
  «Остановить», индикатор, статус. Отмена **забирает владение**: `Cancel`
  поднимает поколение, отменённый проход молчит.
- **Окно, а не панель**: критериев четыре, попап закрывался от клика
  мимо. `SearchWindow` с `Owner`, не `Topmost`; скрывается, не
  уничтожается; «свернуть / развернуть» сняты `SetWindowLong` в
  `SourceInitialized` (`ToolWindow` уродует крестик, `NoResize` мешает
  растягивать). `Dismissed` возвращает клавиатуру в список.
- **`SearchExpression`** — `маска:текст` (двоеточие запрещено в именах;
  первое делит) — для **вывода**: поиск из окна виден в поле. Бинари в
  строку не попали — `HasNonDefaultOptions` подсвечивает `⋮` (BACKLOG).
- **Результаты** — `SearchResultsController._rows` → `Entries` пачками не
  чаще 200 мс. `FileSystemEntry.MatchSnippet` и `ParentFolder` — как
  `OriginalLocation`: одна строка, без параллельной таблицы. Пока
  результаты на экране, `Refresh()` не пересобирает — только
  `PruneMissingAsync` на пуле; повторить — `F5`.
- **Где результат** — от папки поиска (`ResultPath`, Core, тест; не под
  ней — полный путь): `Folder` — столбец «Папка» (`ResultFolderConverter`)
  и вторая строка плитки; `Relative` — подсказка «Значков» и галереи
  (`SetCurrentValue`, привязка имени остаётся) и имя в подвале
  (`PreviewController.ResultsRoot`). Корень — `MainViewModel.ResultsRoot`:
  результаты включаются раньше `Begin`, до него — папка на экране.
  «Перейти к расположению» — `MenuCommandId.GoToLocation` у одной строки
  выдачи (`MenuContext.InSearchResults` →
  `ContextMenuTarget.IsSearchResult`) → `RevealPath`; файл в самой папке
  поиска — `ClearSearch`, намерение берут вернувшиеся строки папки.

## Галерея и оценки

### Запись оценки не пересобирает папку

Правило (ARCHITECTURE, «Правила кода»): клик по звезде не зовёт `Refresh()`.

```
RatingsController.Apply(строки, поле, значение)
   ├ PlanWrite: Edit / Create / None, про Create спрашивает один раз
   ├ CompanionMetadataService.ApplyRatingToMany → один CompositeAction
   └ ApplyResults
       ├ SearchController.Replace: состав видимого тот же → ItemsChanged (эти строки);
       │                            строка выпала из фильтра → полный проход
       └ MainViewModel.ReplaceRows: Entries[i] = новая, выделение назад
```

- **Выделение.** `record` заменяется, и список выкидывает объект из
  `SelectedItems`. Любая пересборка `Entries` (точечная и `SyncEntries`)
  идёт под `IsSyncingRows` — отчёты списка не шлются (иначе замены водили
  панель просмотра по чужим фото), затем приземление (`ListingLanded`,
  `RowsReplaced`): выделение по путям одним вызовом, без прокрутки и
  фокуса.
- **Оценка во всех видах**: «Таблица» — столбец; «Галерея» и «Значки» —
  бейдж: пустой `ContentControl`, шаблон подкладывает триггер на `Rating`;
  «Плитка» — звёзды второй строкой вместо расширения и размера
  (`TileSecondLineConverter`).
- **Сторож** — `DirectoryChange` + `FolderChanges`, решение тика —
  `FolderSession.DecideWatchTick` («Слежение за папкой»): содержимое
  известных строк → перечитать их, не папку. Глушение по времени теряет
  настоящие изменения.
- **Панель просмотра** — `SetPrimary` сравнивает путь + размер + mtime:
  та же строка — перечитать спутников, не декодировать RAW.
- **Клик по звезде или свотчу** уходит хозяину неразрешённым
  (`RatingRequestedEventArgs`: `Clicked`, `Current`); «поставить или
  снять» решает `RatingToggle.Resolve` (Core, тест) против **всех** целей
  — выделение, если показанный файл в нём, иначе один файл; половина
  сплита — про свой. `Shift`+цифры в галерее — `SetColorForSelection` тем
  же правилом. Неудавшаяся запись — `RatingsController.StatusReported`
  (`StatusLine` с уровнем).
- **Служебные файлы.** `ReplaceAtomic` пишет `<файл>.wander-tmp`,
  `File.Replace` — **свой** бэкап `<файл>~RF<hex>.TMP` (не описан у API)
  — оба в `TransientFiles`. Переименование **из** нашего служебного —
  запись содержимого (`WindowsDirectoryWatcher.OnRenamed`).
- Порядок при сортировке по оценке после щелчка по звезде не меняется до
  следующего листинга: строка заменяется на месте (`SearchController.Replace`).
- **`Ctrl+Z`** — `IUndoableAction.MetadataTargets`: непустой = состав не
  изменился, `UndoLast` → `RatingsController.RefreshRowsAsync`;
  `CompositeAction` отдаёт объединение, только если **все** члены —
  метаданные. Отмена переноса — `MovesOnUndo` через `FollowRelocated`
  (WINDOW, «Модель окна»).

### Проход по оценкам — второй

```
RefreshFolderAsync (листинг + свёртка, пул)
   ├→ ChooseView() — только при входе, не на F5
   ├→ _search.SetSource() — строки на экране
   └→ RatingsController.StartPass() → RatedListing.WithRatings() (пул, отмена) → SetSource() с Rating
```

Пятьсот RAW — пятьсот чтений, папка должна появиться раньше. Трогает
только строки с `Companions` и снимки, которые могут нести оценку сами
(`EmbeddedRating.Reads`, после первого раза — из кэша); без тех и других
возвращает **тот же список по ссылке** — UI-проход пропускается. Как
читать — делегат `ReadRatingFor`; отмена по эпохе; `ListingDiff` сверяет
строки `FileSystemEntry.SaysTheSameAs` (с оценкой). **Сортировка по
оценке** — `SortKey.Rating` в `EntryComparers`: первый проход при пустых
оценках (= по имени), второй пересортировывает той же
`EntryComparers.Sort`, что `SystemIOFileSystem.Enumerate` (компаратор имён
ординальный — TECHDEBT). Неоценённое = 0 — папка не переставляется, пока
null'ы становятся нулями. **Перечитывание той же папки** (`F5`, сторож,
порядок) несёт оценки с экрана (`RatedListing.CarryRatings`) до нового
прохода, при сортировке по оценке — сразу в её порядке: иначе фильтр по
звёздам на миг прятал все снимки.

### Фильтр — внутри `SearchController`

`RatingFilter` там же, где фильтр по имени: проекция одна, два фильтра —
гонка. `Reset()` снимает оба. **Набор, а не порог** — два битовых набора
(оценки, метки): клик — только этот элемент (решение человека 2026-10-22;
было «и выше»), `Ctrl` + клик — добавить или убрать один; ранг 0 — «без
оценки». Горит выбранное
(`RatingFilter.HasRank`, `FilterStarConverter`). Клик разложен
(`ReadFilterGesture` / `ClickRankFilter`, `ClickColorFilter`): харнесс
клавиатуру не трогает. Папки не отбрасываются. Первая проекция после
смены фильтра — «перестройка» (флаг в `FilteredChanged`).

### Папка со снимками и автовыбор вида

`ImageFolderProbe.IsImageFolder` — чистая функция от листинга и правил
спутников: знаменатель — содержательные файлы (не спутники, не бэкапы, не
подпапки), иначе папка с `.pp3` у каждого RAW набирает ровно 50 %;
минимума нет. Расширения — `Icons/ImageFormats`, один список с панелью
просмотра и миниатюрами.

**Вид — у папки.** `Folders/ViewChoice.Decide` (Core, тест) — одно
правило на приходе в любую папку: закрепление → оно; автогалерея включена,
не корзина и папка со снимками (`ImageFolderProbe`, лениво) → «Галерея»;
иначе `AppSettings.DefaultViewMode` (из коробки «Значки»). Ответ — вид и
`ViewReason` (закреплён / авто: снимки / по умолчанию) для подписи «Эта
папка (…)». `F5` вид не трогает (`arriving`). Выбор в меню и
`Ctrl+Shift+1/2/6/7` — **закрепление за папкой**; «Автоматически»
снимает; «Сделать видом по умолчанию» пишет настройку и снимает
закрепление с этой папки. `ViewMode` — в `Core/Folders`; хранение —
`FolderSettingsBook` (`folders.json`, ARCHITECTURE «Состояние и логи»).

**Сортировка — тоже у папки** (решение человека 2026-09-28): любой выбор
порядка (меню «Вид», меню фона, заголовок таблицы) закрепляет **весь**
`SortOptions` за папкой (`FolderRecord.Sort`, `FolderSettingsBook.SetSort`);
остальные — по `AppSettings.SortKey` / `SortAscending` /
`GroupFoldersFirst`. `MainViewModel.CurrentSort` — закрепление, иначе
умолчание: по нему листинг, пересортировка выдачи, галочки меню, стрелка
заголовка (`RaiseSort`). «По умолчанию» снимает, «Сделать сортировкой по
умолчанию» пишет настройку и снимает; смена умолчания перечитывает только
папку без своего порядка. Дерево — по имени, папки сверху.

Чужой `desktop.ini`: перечисление видит его до фильтра видимости; на
приходе, на пуле, читается `[ViewState] FolderType=`
(`Folders/DesktopIni`, тест): `Pictures` / `Photos` — ещё один факт
`ViewChoice.Decide` («Галерея», «авто: снимки»). Не пишется. Читаются
первые 64 КБ (`DesktopIni.Head`; аудит 2026-11-18, В9) — и у плитки папки
(`FolderPictures`).

### Фон галереи — палитра

`GalleryBackground` (Light / Grey / Dark) в Core, яркость тёмных —
`GalleryGreyLevel` / `GalleryDarkLevel`. У каждой темы свой выбор
(решение человека 2026-10-09): `AppSettings.GalleryBackground` — светлой,
`GalleryBackgroundDark` — тёмной; `SettingsViewModel.GalleryBackground` —
выбор показанной темы (`FollowingTheme`). `GalleryPalette` (App) из трёх
чисел собирает **весь** набор: фон, подпись, приглушённый, ховер,
выделение, рамки — роли двигаются вместе (тёмный фон с голубым
Проводника — лайтбоксы ярче фото); на тёмном подсветка — подъём фона
(`Tone.Lift`), подпись — самый тихий тон с контрастом 4,5:1
(`Tone.Quietest`); арифметика — `Core/Appearance/Tone` (тест). `Light` —
светлый в обеих темах (решение человека 2026-10-09), в тёмной — на тон
темнее. Фон самого окна, по теме, — `Plain`. `IsDark` — что ещё в галерее
идёт за фоном (`ThemeScope`, WINDOW «Цвета — один словарь»). Панель просмотра
берёт фон только под картинкой.

## Пины — `Wander.Core/Pins/`

Пин — долгоживущая пометка файла или папки (поведение — DONE, «Пины»;
остаток — PLAN, «Пины»); в папку ничего не пишется. **`PinBook`** — целиком в памяти, только UI-поток:
ключ папки → имя → `PinRecord` (имя, дата UTC, «в корзине»); пин папки —
запись в родителе; без регистра. Наружу — пути, ключи книга считает сама
по снимку томов (`SetVolumes`). Каждая правка — событие `Changed` →
`_pinsDirty` и запись тем же дебаунсом, что `state.json`; `pins.json` —
`JsonPinStore` (образец `JsonFolderSettingsStore`: `.tmp` + `Move`,
`InstanceLock`, файл новее не пишется). В лог: `Pins loaded`, `Pin
volumes`, `Pins set` / `taken off`, `Pins follow`, `Pins swept`, `Pins of
deleted items`, `Pins of a folder that is gone`.

- **Ключ** — `PinKeys`: на съёмном томе `volume:<серийник X8>\путь под
  корнем`, иначе путь как есть; том, смонтированный в папку, — по корню
  хозяина. Ключ тома, которого нет в снимке, в путь не разворачивается:
  такие пины не видны, не следуют и не чистятся. Снимок —
  `DriveInfo.GetDrives` + `IVolumeInfoProvider.Describe` на пуле, на
  старте и по `IVolumeChanges`; листинг его не читает.
- **Следование** — `Follow(пары)`: запись и всё под папкой, ключ заново из
  нового пути; все пары разом (пакетное может поменять имена местами);
  смена регистра — не перенос; повтор безвреден. Зовут через `FollowPins`:
  `FollowRelocated` (`PathHolder.Pins` — перенос, переименование папки,
  `Ctrl+Z`), одиночное переименование файла, пакетное. Пары сторожа —
  `FollowWatchedPins`, по одной в порядке событий. **Эхо своего
  переноса** — `OwnMoves`: пропускается только точная пара (`from`, `to`)
  своего `FollowPins` за последние 30 с, и только первое её эхо; `b → c`
  после своего `a → b` и повтор той же пары — ведутся. Обмен через
  временное имя приходит одной парой: половины с временным именем сторож
  отбрасывает.
- **Удаление** — в корзину: `MarkRecycled` (и всё под папкой) — не виден,
  не чистится; вернулся — признак снимает листинг. Безвозвратно (и
  «корзина не взяла») — `Forget`.
- **Чистка** — `Sweep(папка, все имена, removeGone)`: только листинг
  `RefreshFolderAsync`, дошедший до конца (имена — до отсева скрытых и
  спутников), только путь на диске; `AppSettings.RemoveGonePins`
  (по умолчанию да; контрол — PLAN, «Пины»). Не чистит, если за время листинга
  книга изменилась (`PinBook.Version`), перечитан снимок томов или он ещё
  не свежий, шла операция или переименование — имена могли опоздать к
  переносу пина.
- **Пин в строке** — `FileSystemEntry.IsPinned`, входит в
  `SaysTheSameAs`. Ставит книга (`PinBook.Mark`, книга спрашивается раз на
  папку) в единственных точках посадки: `PublishRows` и `LandResults`;
  только где `CanPinHere` — путь на диске и поиск из него, не места
  оболочки, архив, устройство. Книга изменилась (клавиша, следование,
  чистка, пришёл снимок томов) — `ShowPins`: строки, у которых пин стал
  другим, подменяются `SearchController.Replace` (в результатах поиска —
  `ReplaceRows`), без пересборки; серия пинов — одна подмена после.
  Полный экран перечитывает строки по `PinsShown`.
- **Клавиша** — `AppSettings.PinKey` (`\`, `` ` ``, `Insert`; по
  физической клавише `Oem5`, `Oem3`, `Insert`), без модификаторов.
  Цели — выделение (`PinToggle`: все с пином — снять, иначе поставить);
  щелчок по колонке, полный экран, половина сплита — один файл; панель
  просмотра — как её звёзды. До свежего снимка томов клавиша ничего не
  делает (строка в лог). Нажатие обработано — WPF не шлёт символ в
  type-ahead.
- **Только пины** — признак `RatingFilter.Pins` в предикате
  `SearchController` вместе со звёздами («и»); папки остаются только с
  пином (`RatingFilter.Keeps`); `Shift`+клавиша пина переключает там, где
  видна кнопка (не для `Insert`: `Shift+Ins` — вставка); помнится
  по папке (`FolderPlace.FilterPins`) при «Запоминать фильтр». Снят
  последний пин папки — фильтр выключается сам (`UpdatePinCount`); к
  результатам поиска фильтр не применяется, как и звёзды.
- **Плашка «Пины»** — третья слева, под «Компьютером»
  (`FolderTreesView`, строки `PinsRow`, `PinsSplitter`; высота —
  `AppState.PinsHeight`, видна и развёрнута — `IsPinsVisible`,
  `IsPinsExpanded`). Нет пинов — нет плашки; крестик закрывает, галочка
  «Пины» в меню «Вид» возвращает. Дерево — `PinTree`: узел —
  папка с пинами или предок, под которым расходятся две ветки (серый, не
  нажимается). Число — пины в виду (без корзины и отключённых томов).
  Папки проверяются на пуле при показе и по `Changed`: том на месте, папки
  нет, чистка включена — `Forget`, если книга за проверку не менялась
  (`PinBook.Version`). Клавиатуры в плашке нет — только мышь.
- **Список пинов** — место `shell:WanderPins` (все) и
  `shell:WanderPins\<папка>`; листинг — ветка `RefreshShellAsync` по путям
  из книги (`GetEntry` на пуле), правка книги — перечитать (`ShowPins` →
  `Refresh`), снятый пин выпадает. Строки — файлы: переименование,
  удаление, операции меню; само место — только чтение (вставка, новая
  папка, drop — нет). Пропавший файл на месте тома — пин снимается при
  включённой чистке. Все пины — плоско с колонкой «Папка», групп нет
  (BACKLOG, «Все пины — группами по папкам»).
- **Значок** — флажок с вырезом, маджента (решение человека 2026-12-15;
  примерка `docs/prototypes/pin-mark/`, артборд `Flags`, форма А):
  `PinShape`, `PinGlyph`, кисти `PinMark`, `PinMarkHover`, `BadgePin`.
  Вид плашки и списка — примерка `docs/prototypes/pins/`.
- **Отступления от спеки**: плашка — своя `PinsPanelViewModel` и
  `ItemsControl`, не `Pane` / `PanelRules` / `WindowZone` — дерево из
  книги, не с диска (TECHDEBT, «Плашка „Пины“ без клавиатуры»); список
  пинов садится через `RefreshShellAsync` / `PublishRows`, не
  `LandResults` — выбор вида и пересписок без дёрганья; порядок плашек —
  закладки, «Компьютер», пины; раскладка колонки — `PaneSizes.Column`, не
  `PanelRules` (WINDOW, «Навигация и дерево»); отказ чистки на неполном
  листинге — структурный (`SweepPins` только после успешного `await` и
  проверки токена), теста в Core нет.
