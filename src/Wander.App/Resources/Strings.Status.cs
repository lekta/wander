namespace Wander.App.Resources;

/// <summary>
/// Статусная строка, подтверждения и отчёты об ошибках.
///
/// <para>
/// Часть <see cref="Strings"/>, разложенная по файлам: ключей больше
/// четырёхсот, и одним файлом на полторы тысячи строк пользоваться нельзя.
/// Ресурсы при этом лежат в одном <c>Strings.resx</c> — делить ещё и его
/// значило бы искать ключ по нескольким <c>ResourceManager</c> подряд, а
/// выигрыш тот же самый. Разбор — в REJECTED.md.
/// </para>
/// </summary>
public static partial class Strings {
    /// <summary>Путь не найден: {0}</summary>
    public static string StatusPathNotFound => Get(nameof(StatusPathNotFound));

    /// <summary>Играет: {0}, {1} из {2}</summary>
    public static string StatusSoundPlayingTip => Get(nameof(StatusSoundPlayingTip));

    /// <summary>Остановить звук</summary>
    public static string StatusSoundStop => Get(nameof(StatusSoundStop));

    /// <summary>Не удалось открыть: {0}</summary>
    public static string StatusOpenFailed => Get(nameof(StatusOpenFailed));

    /// <summary>Некуда перетаскивать: целевая папка не определена.</summary>
    public static string StatusNoDropTarget => Get(nameof(StatusNoDropTarget));

    /// <summary>Перетаскивание не удалось: {0}</summary>
    public static string StatusDropFailed => Get(nameof(StatusDropFailed));

    /// <summary>Ярлыки на этой платформе не поддерживаются.</summary>
    public static string StatusShortcutsUnsupported => Get(nameof(StatusShortcutsUnsupported));

    /// <summary>Не удалось создать ярлык для «{0}»: {1}</summary>
    public static string StatusShortcutFailed => Get(nameof(StatusShortcutFailed));

    /// <summary>Создано ярлыков: {0} в {1}</summary>
    public static string StatusShortcutsCreated => Get(nameof(StatusShortcutsCreated));

    /// <summary>Не удалось открыть браузер: {0}</summary>
    public static string StatusBrowserFailed => Get(nameof(StatusBrowserFailed));

    /// <summary>Лог не ведётся.</summary>
    public static string StatusNoLogging => Get(nameof(StatusNoLogging));

    /// <summary>Файл лога не найден.</summary>
    public static string StatusNoLogFile => Get(nameof(StatusNoLogFile));

    /// <summary>Не удалось открыть лог: {0}</summary>
    public static string StatusOpenLogFailed => Get(nameof(StatusOpenLogFailed));

    /// <summary>Не удалось открыть журнал действий: {0}</summary>
    public static string StatusJournalFailed => Get(nameof(StatusJournalFailed));

    /// <summary>Скопирован текст из панели просмотра: {0} симв.</summary>
    public static string StatusTextCopied => Get(nameof(StatusTextCopied));
    public static string StatusPictureCopying => Get(nameof(StatusPictureCopying));
    public static string StatusPictureCopied => Get(nameof(StatusPictureCopied));
    public static string StatusPictureCopyFailed => Get(nameof(StatusPictureCopyFailed));

    /// <summary>Дальше в найденном этого текста нет — поиск в файле пошёл с начала</summary>
    public static string StatusFindNoMoreFiles => Get(nameof(StatusFindNoMoreFiles));

    /// <summary>Не удалось показать свойства: {0}</summary>
    public static string StatusPropertiesFailed => Get(nameof(StatusPropertiesFailed));

    /// <summary>Не удалось открыть с помощью: {0}</summary>
    public static string StatusOpenWithFailed => Get(nameof(StatusOpenWithFailed));

    /// <summary>Не удалось открыть терминал: {0}</summary>
    public static string StatusTerminalFailed => Get(nameof(StatusTerminalFailed));

    /// <summary>Скопировано в буфер обмена: {0}</summary>
    public static string StatusCopiedToClipboard => Get(nameof(StatusCopiedToClipboard));

    /// <summary>Буфер обмена занят: {0}</summary>
    public static string StatusClipboardBusy => Get(nameof(StatusClipboardBusy));

    /// <summary>Удаление не удалось: {0}</summary>
    public static string StatusDeleteFailed => Get(nameof(StatusDeleteFailed));

    /// <summary>Отменено: {0}</summary>
    public static string StatusUndone => Get(nameof(StatusUndone));

    /// <summary>Не удалось отменить {0}: {1}</summary>
    public static string StatusUndoFailed => Get(nameof(StatusUndoFailed));

    /// <summary>Откат не удался: {0}</summary>
    public static string StatusUndoError => Get(nameof(StatusUndoError));

    /// <summary>Отменено: {0}; не вернулось {1}: {2}</summary>
    public static string StatusUndonePartly => Get(nameof(StatusUndonePartly));

    /// <summary>Откат остановлен; {0} вернёт следующий Ctrl+Z</summary>
    public static string StatusUndoStopped => Get(nameof(StatusUndoStopped));

    /// <summary>«{0}»</summary>
    public static string StatusNamedOne => Get(nameof(StatusNamedOne));

    /// <summary>«{0}» и ещё {1}</summary>
    public static string StatusNamedMany => Get(nameof(StatusNamedMany));

    /// <summary>Откат</summary>
    public static string ProgressUndoing => Get(nameof(ProgressUndoing));

    /// <summary>Подсчёт…</summary>
    public static string ProgressWeighing => Get(nameof(ProgressWeighing));

    /// <summary>Переименовано вместе со спутниками: {0}</summary>
    public static string StatusRenamedWithCompanions => Get(nameof(StatusRenamedWithCompanions));

    /// <summary>Переименование не удалось: {0}</summary>
    public static string StatusRenameFailed => Get(nameof(StatusRenameFailed));

    /// <summary>Переименовано: {0}</summary>
    public static string StatusBatchRenamed => Get(nameof(StatusBatchRenamed));

    /// <summary>Переименовать группой можно только файлы или только папки</summary>
    public static string StatusBatchRenameMixed => Get(nameof(StatusBatchRenameMixed));

    /// <summary>Скопировано элементов: {0}</summary>
    public static string StatusCopied => Get(nameof(StatusCopied));

    /// <summary>Вырезано элементов: {0}</summary>
    public static string StatusCut => Get(nameof(StatusCut));

    /// <summary>Уже в этой папке, вырезание снято</summary>
    public static string StatusCutAlreadyHere => Get(nameof(StatusCutAlreadyHere));

    /// <summary>Вставка не удалась: {0}</summary>
    public static string StatusPasteFailed => Get(nameof(StatusPasteFailed));

    /// <summary>Текст из буфера вставлен файлом {0}</summary>
    public static string StatusPastedText => Get(nameof(StatusPastedText));

    /// <summary>Картинка из буфера вставлена файлом {0}</summary>
    public static string StatusPastedImage => Get(nameof(StatusPastedImage));

    /// <summary>Буфер обмена прочитать не удалось — вставка не сделана</summary>
    public static string StatusPasteUnreadable => Get(nameof(StatusPasteUnreadable));

    /// <summary>Не вставлено: в буфере нет файлов, текста или картинки (форматы: {0})</summary>
    public static string StatusPasteNothing => Get(nameof(StatusPasteNothing));

    /// <summary>Не вставлено: картинка — в буфере был и текст</summary>
    public static string PasteLeftImageForText => Get(nameof(PasteLeftImageForText));

    /// <summary>Не вставлено: текст — в буфере были и файлы</summary>
    public static string PasteLeftTextForFiles => Get(nameof(PasteLeftTextForFiles));

    /// <summary>Не вставлено: картинка — в буфере были и файлы</summary>
    public static string PasteLeftImageForFiles => Get(nameof(PasteLeftImageForFiles));

    /// <summary>Не удалось создать: {0}</summary>
    public static string StatusCreateFailed => Get(nameof(StatusCreateFailed));

    /// <summary>Ошибка: {0}</summary>
    public static string StatusError => Get(nameof(StatusError));

    /// <summary>Операция отменена.</summary>
    public static string StatusCancelled => Get(nameof(StatusCancelled));

    /// <summary>Папка уже в закладках.</summary>
    public static string StatusAlreadyBookmarked => Get(nameof(StatusAlreadyBookmarked));

    /// <summary>Добавлено в закладки: {0}</summary>
    public static string StatusBookmarkAdded => Get(nameof(StatusBookmarkAdded));

    /// <summary>Элементов: {0:N0}</summary>
    public static string StatusItems => Get(nameof(StatusItems));

    /// <summary>Элементов: {0:N0} (скрыто: {1:N0})</summary>
    public static string StatusItemsWithHidden => Get(nameof(StatusItemsWithHidden));

    /// <summary>Подходит {0:N0} из {1:N0} по запросу «{2}»</summary>
    public static string StatusFilterMatches => Get(nameof(StatusFilterMatches));

    /// <summary>Удалено безвозвратно: {0}</summary>
    public static string StatusDeleted => Get(nameof(StatusDeleted));

    /// <summary>Удалено безвозвратно: {0}, с ошибкой: {1}{2}</summary>
    public static string StatusDeletedPartly => Get(nameof(StatusDeletedPartly));

    /// <summary>В корзину отправлено: {0}</summary>
    public static string StatusRecycled => Get(nameof(StatusRecycled));

    /// <summary>удалено безвозвратно: {0} (корзина не приняла)</summary>
    public static string StatusRecycledForGood => Get(nameof(StatusRecycledForGood));

    /// <summary>уже нет: {0}</summary>
    public static string StatusDeleteAlreadyGone => Get(nameof(StatusDeleteAlreadyGone));

    /// <summary>В корзину отправлено: {0}, с ошибкой: {1}{2}</summary>
    public static string StatusRecycledPartly => Get(nameof(StatusRecycledPartly));

    /// <summary>{0} {1} в {2}</summary>
    public static string StatusBatchDone => Get(nameof(StatusBatchDone));

    /// <summary>пропущено {0}</summary>
    public static string StatusBatchSkipped => Get(nameof(StatusBatchSkipped));

    /// <summary>отменено {0}</summary>
    public static string StatusBatchCancelled => Get(nameof(StatusBatchCancelled));
    public static string StatusBatchLeftInSource => Get(nameof(StatusBatchLeftInSource));

    /// <summary>пропущено с именем не для диска {0}</summary>
    public static string StatusBatchSkippedNames => Get(nameof(StatusBatchSkippedNames));
    public static string JournalItemLeftInSource => Get(nameof(JournalItemLeftInSource));

    /// <summary>с ошибкой {0}{1}</summary>
    public static string StatusBatchFailed => Get(nameof(StatusBatchFailed));

    /// <summary>Восстановлено: {0}</summary>
    public static string StatusRestored => Get(nameof(StatusRestored));

    /// <summary>Восстановлено: {0}, не удалось: {1} (например, «{2}»)</summary>
    public static string StatusRestoredPartly => Get(nameof(StatusRestoredPartly));

    /// <summary>Переместить?</summary>
    public static string ConfirmMoveTitle => Get(nameof(ConfirmMoveTitle));

    /// <summary>Переместить элемент?  Откуда: {0} Куда:   {1}</summary>
    public static string ConfirmMoveOne => Get(nameof(ConfirmMoveOne));

    /// <summary>Переместить {0} в: {1}?</summary>
    public static string ConfirmMoveMany => Get(nameof(ConfirmMoveMany));

    /// <summary>Выйти из Wander?</summary>
    public static string ExitWithOperationsTitle => Get(nameof(ExitWithOperationsTitle));

    /// <summary>Идут операции: {0}. Прервать их и выйти?</summary>
    public static string ExitWithOperationsMessage => Get(nameof(ExitWithOperationsMessage));

    /// <summary>Язык интерфейса</summary>
    public static string RestartLanguageTitle => Get(nameof(RestartLanguageTitle));

    /// <summary>Язык сменится после перезапуска. Перезапустить Wander сейчас?</summary>
    public static string RestartLanguageMessage => Get(nameof(RestartLanguageMessage));

    /// <summary>Wander — отчёт об ошибке</summary>
    public static string CrashTitle => Get(nameof(CrashTitle));

    /// <summary>Wander аварийно завершается.</summary>
    public static string CrashFatal => Get(nameof(CrashFatal));

    /// <summary>В Wander произошла неожиданная ошибка.</summary>
    public static string CrashNonFatal => Get(nameof(CrashNonFatal));

    /// <summary>Wander не запустился.  {0}: {1}</summary>
    public static string CrashStartupFailed => Get(nameof(CrashStartupFailed));

    /// <summary>В Wander произошла неожиданная ошибка.  {0}: {1}  Подгото…</summary>
    public static string CrashFallbackPrompt => Get(nameof(CrashFallbackPrompt));

    /// <summary>Wander может собрать архив с отчётом (zip), показать его …</summary>
    public static string CrashExplain => Get(nameof(CrashExplain));

    /// <summary>Приложить лог этого сеанса — с ним разбираться гораздо…</summary>
    public static string CrashIncludeLog => Get(nameof(CrashIncludeLog));

    /// <summary>Приложить лог этого сеанса — с ним разбираться гораздо…; пути заменены метками</summary>
    public static string CrashIncludeLogMasked => Get(nameof(CrashIncludeLogMasked));

    /// <summary>Подготовить отчёт</summary>
    public static string CrashPrepare => Get(nameof(CrashPrepare));

    /// <summary>Закрыть</summary>
    public static string CrashClose => Get(nameof(CrashClose));

    /// <summary>файл открыт в: {0}</summary>
    public static string ErrorFileInUse => Get(nameof(ErrorFileInUse));

    /// <summary>файл занят другой программой</summary>
    public static string ErrorInUse => Get(nameof(ErrorInUse));

    /// <summary>нет места на {0}</summary>
    public static string ErrorDiskFull => Get(nameof(ErrorDiskFull));

    /// <summary>файл больше 4 ГБ, а диск {0} — FAT32</summary>
    public static string ErrorFileTooLargeForFat32 => Get(nameof(ErrorFileTooLargeForFat32));

    /// <summary>на {0} есть место, но в папке кончились записи: у FAT32 их в папке до 65 534, длинное имя занимает несколько — разложите по папкам</summary>
    public static string ErrorFatFolderFull => Get(nameof(ErrorFatFolderFull));

    /// <summary>в корне {0} больше не помещается записей — у FAT их число в корне ограничено; положите в папку</summary>
    public static string ErrorFatRootFull => Get(nameof(ErrorFatRootFull));

    /// <summary>архив защищён паролем</summary>
    public static string ErrorArchiveLocked => Get(nameof(ErrorArchiveLocked));

    /// <summary>запись не читается — архив повреждён или продолжается в другом томе</summary>
    public static string ErrorArchiveEntryUnreadable => Get(nameof(ErrorArchiveEntryUnreadable));

    /// <summary>устройство отключено или не готово</summary>
    public static string ErrorDeviceGone => Get(nameof(ErrorDeviceGone));

    /// <summary>устройство перестало отвечать — камера выключилась или уснула: включите её и повторите</summary>
    public static string ErrorDeviceAsleep => Get(nameof(ErrorDeviceAsleep));

    /// <summary>ошибка чтения с диска — носитель или кабель</summary>
    public static string ErrorReadFailed => Get(nameof(ErrorReadFailed));

    /// <summary>копия не совпала с оригиналом — носитель или кабель</summary>
    public static string ErrorCopyMismatch => Get(nameof(ErrorCopyMismatch));

    /// <summary>ссылка на папку — не копируется</summary>
    public static string ErrorLinkNotCopied => Get(nameof(ErrorLinkNotCopied));
    public static string ErrorMoveBackSourceNotEmpty => Get(nameof(ErrorMoveBackSourceNotEmpty));

    /// <summary>Извлечь {0}</summary>
    public static string ActionEjectDrive => Get(nameof(ActionEjectDrive));

    /// <summary>{0} можно вынимать</summary>
    public static string StatusEjected => Get(nameof(StatusEjected));

    /// <summary>Windows не предлагает извлечь {0} отсюда — попробуйте «Безопасное извлечение» на панели задач</summary>
    public static string StatusEjectNoVerb => Get(nameof(StatusEjectNoVerb));

    /// <summary>{0} не извлечён: {1}</summary>
    public static string StatusEjectBusy => Get(nameof(StatusEjectBusy));

    /// <summary>«{0}» занят операцией Wander: {1}</summary>
    public static string ErrorClaimedByOperation => Get(nameof(ErrorClaimedByOperation));

    /// <summary>«{0}» не может быть именем файла</summary>
    public static string ErrorInvalidName => Get(nameof(ErrorInvalidName));

    /// <summary>{0}; под новым именем осталось: {1}, Ctrl+Z вернёт</summary>
    public static string ErrorRenameSplit => Get(nameof(ErrorRenameSplit));

    /// <summary>Wander: {0}</summary>
    public static string HolderWander => Get(nameof(HolderWander));

    /// <summary>миниатюра</summary>
    public static string HolderThumbnail => Get(nameof(HolderThumbnail));

    /// <summary>поиск по содержимому</summary>
    public static string HolderContentSearch => Get(nameof(HolderContentSearch));

    /// <summary>Над этим идёт операция Wander — подробности в панели просмотра</summary>
    public static string WorkBadgeHint => Get(nameof(WorkBadgeHint));

    /// <summary>«{0}» не помещается в корзину: путь длиннее 259 знаков или у диска нет корзины. Ничего не удалено; Shift+Delete удаляет безвозвратно</summary>
    public static string ErrorRecycleUnavailable => Get(nameof(ErrorRecycleUnavailable));

    /// <summary>Файл занят</summary>
    public static string DeleteInUseTitle => Get(nameof(DeleteInUseTitle));

    /// <summary>Не удалось удалить «{0}»: {1}.  Закройте его там и нажмите «Повторить».</summary>
    public static string DeleteInUseOne => Get(nameof(DeleteInUseOne));

    /// <summary>Не удалось удалить {0} — они заняты. Например, «{1}»: {2}.  Закройте их там и нажмите «Повторить».</summary>
    public static string DeleteInUseMany => Get(nameof(DeleteInUseMany));

    /// <summary>Корзины нет</summary>
    public static string ReplaceForGoodTitle => Get(nameof(ReplaceForGoodTitle));

    /// <summary>У этого диска нет корзины: файлы, которые заменяются, удалятся навсегда, начиная с «{0}». Ответ — для всей операции.</summary>
    public static string ReplaceForGoodNoBin => Get(nameof(ReplaceForGoodNoBin));

    /// <summary>Путь слишком длинный для корзины: файлы, которые заменяются, удалятся навсегда, начиная с «{0}». Ответ — для всей операции.</summary>
    public static string ReplaceForGoodTooLong => Get(nameof(ReplaceForGoodTooLong));

    /// <summary>Заменить навсегда</summary>
    public static string ReplaceForGoodAction => Get(nameof(ReplaceForGoodAction));

    /// <summary>Пути в .sfz не поправить</summary>
    public static string SfzRelinkTitle => Get(nameof(SfzRelinkTitle));

    /// <summary>Ссылки на сэмплы в «{0}» (строка {1}) после переноса не поправить: {2}. Без правки они станут битыми.</summary>
    public static string SfzRelinkText => Get(nameof(SfzRelinkText));

    /// <summary>И ещё мест: {0}.</summary>
    public static string SfzRelinkMore => Get(nameof(SfzRelinkMore));

    /// <summary>путь записан переменной или абсолютным</summary>
    public static string SfzRelinkFixed => Get(nameof(SfzRelinkFixed));

    /// <summary>пути под одним default_path разъехались или файл общий для нескольких инструментов</summary>
    public static string SfzRelinkSpread => Get(nameof(SfzRelinkSpread));

    /// <summary>сэмплы на другом диске</summary>
    public static string SfzRelinkOtherDrive => Get(nameof(SfzRelinkOtherDrive));

    /// <summary>правка нужна во включаемом файле, который остаётся на месте</summary>
    public static string SfzRelinkNotMoved => Get(nameof(SfzRelinkNotMoved));

    /// <summary>в однобайтовой кодировке файла не записать новый путь</summary>
    public static string SfzRelinkEncoding => Get(nameof(SfzRelinkEncoding));

    /// <summary>Без правки путей</summary>
    public static string SfzRelinkAction => Get(nameof(SfzRelinkAction));

    /// <summary>Папки больше нет</summary>
    public static string UndoFolderGoneTitle => Get(nameof(UndoFolderGoneTitle));

    /// <summary>Папки {0} больше нет — её удалили или переименовали.  Вернуть туда {1} не получится. Выберите другую папку.</summary>
    public static string UndoFolderGoneMessage => Get(nameof(UndoFolderGoneMessage));

    /// <summary>Выбрать папку…</summary>
    public static string UndoFolderGonePick => Get(nameof(UndoFolderGonePick));

    /// <summary>Куда вернуть {0}</summary>
    public static string UndoFolderGonePickTitle => Get(nameof(UndoFolderGonePickTitle));

    /// <summary>«{0}» был занят{1} — отпущен через {2:0.0} с</summary>
    public static string StatusWasBusyOne => Get(nameof(StatusWasBusyOne));

    /// <summary>«{0}» и ещё {1} были заняты{2} — отпущены через {3:0.0} с</summary>
    public static string StatusWasBusyMany => Get(nameof(StatusWasBusyMany));

    /// <summary>В буфере обмена файл, которого нет на диске (вложение письма, файл внутри архива) — вставить его Wander не может</summary>
    public static string StatusClipboardVirtualFiles => Get(nameof(StatusClipboardVirtualFiles));

    /// <summary>Скопировано внутри Wander: системный буфер обмена сейчас занят другим приложением</summary>
    public static string StatusClipboardNotShared => Get(nameof(StatusClipboardNotShared));

    /// <summary>Выбрано: {0} - {1}</summary>
    public static string StatusSelection => Get(nameof(StatusSelection));

    /// <summary>, папок: {0} (размер не считается)</summary>
    public static string StatusSelectionFolders => Get(nameof(StatusSelectionFolders));

    /// <summary>{0}: {1} px. Ctrl + нажать колёсико - вернуть {2} px</summary>
    public static string StatusViewSize => Get(nameof(StatusViewSize));

    /// <summary>{0}: {1} px (стандартный)</summary>
    public static string StatusViewSizeDefault => Get(nameof(StatusViewSizeDefault));

    /// <summary>Подходит {0} из {1} по фильтру оценок</summary>
    public static string StatusRatingFilterMatches => Get(nameof(StatusRatingFilterMatches));

    /// <summary>Создать файл оценки?</summary>
    public static string ConfirmCreateSidecarTitle => Get(nameof(ConfirmCreateSidecarTitle));

    /// <summary>У снимка «{1}» нет файла с оценкой. Рядом будет создан «{0}» — в нём и сохранится оценка.  Отменить создание можно через Ctrl+Z.</summary>
    public static string ConfirmCreateSidecar => Get(nameof(ConfirmCreateSidecar));

    /// <summary>Внимание: RawTherapee применяет профиль по-умолчанию (Auto-Matched Curve)…</summary>
    public static string ConfirmCreateSidecarPp3Warning => Get(nameof(ConfirmCreateSidecarPp3Warning));

    /// <summary>Поиск: найдено {0:N0}, просмотрено {1:N0}</summary>
    public static string StatusSearching => Get(nameof(StatusSearching));

    /// <summary>Найдено {0:N0} по запросу «{1}» (просмотрено файлов: {2:N0})</summary>
    public static string StatusSearchFound => Get(nameof(StatusSearchFound));

    /// <summary>Ничего не найдено по запросу «{0}»</summary>
    public static string StatusSearchNothing => Get(nameof(StatusSearchNothing));

    /// <summary>Поиск остановлен, найдено: {0:N0}</summary>
    public static string StatusSearchStopped => Get(nameof(StatusSearchStopped));

    /// <summary>— показаны первые {0:N0}</summary>
    public static string StatusSearchTruncated => Get(nameof(StatusSearchTruncated));

    /// <summary> — не удалось прочитать файлов: {0}</summary>
    public static string StatusSearchUnreadable => Get(nameof(StatusSearchUnreadable));

    /// <summary>У {0} снимков нет файла с оценкой. Рядом с каждым будет создан файл «{1}» — в нём и сохранится оценка.  Отменить создание можно через Ctrl+Z, одним нажатием на всю пачку.</summary>
    public static string ConfirmCreateSidecarMany => Get(nameof(ConfirmCreateSidecarMany));

    /// <summary>Оценка {0} — файлов: {1}</summary>
    public static string StatusRatingApplied => Get(nameof(StatusRatingApplied));

    /// <summary>Оценка снята — файлов: {0}</summary>
    public static string StatusRatingCleared => Get(nameof(StatusRatingCleared));

    /// <summary>Метка поставлена — файлов: {0}</summary>
    public static string StatusColorApplied => Get(nameof(StatusColorApplied));

    /// <summary>Метка снята — файлов: {0}</summary>
    public static string StatusColorCleared => Get(nameof(StatusColorCleared));

    /// <summary>Не записано в спутник: {0}{1}</summary>
    public static string StatusRatingNotWritten => Get(nameof(StatusRatingNotWritten));

    /// <summary>Не записано в спутники — файлов: {0}{1}</summary>
    public static string StatusRatingNotWrittenMany => Get(nameof(StatusRatingNotWrittenMany));

    /// <summary>нет прав на запись</summary>
    public static string ErrorNoWriteAccess => Get(nameof(ErrorNoWriteAccess));

    /// <summary>{0} — настройки не сохраняются</summary>
    public static string TitleYielding => Get(nameof(TitleYielding));

    /// <summary>файла больше нет на устройстве — телефон обновил список файлов: обновите папку (F5)</summary>
    public static string ErrorDeviceFileGone => Get(nameof(ErrorDeviceFileGone));

    /// <summary>Пин поставлен — файлов: {0}</summary>
    public static string StatusPinSet => Get(nameof(StatusPinSet));

    /// <summary>Пин снят — файлов: {0}</summary>
    public static string StatusPinRemoved => Get(nameof(StatusPinRemoved));

    /// <summary>Пинов показано: {0} из {1}</summary>
    public static string StatusPinFilterMatches => Get(nameof(StatusPinFilterMatches));
}
