namespace Wander.App.Resources;

/// <summary>
/// Меню и навигация: главное меню, контекстное, адресная строка, закладки.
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
    /// <summary>Назад (Alt+←)</summary>
    public static string NavBack => Get(nameof(NavBack));

    /// <summary>Вперёд (Alt+→)</summary>
    public static string NavForward => Get(nameof(NavForward));

    /// <summary>Вверх (Alt+↑ / Backspace)</summary>
    public static string NavUp => Get(nameof(NavUp));

    /// <summary>Вид</summary>
    public static string MenuView => Get(nameof(MenuView));

    /// <summary>Действия</summary>
    public static string MenuOperations => Get(nameof(MenuOperations));

    /// <summary>Таблица</summary>
    public static string MenuViewDetails => Get(nameof(MenuViewDetails));

    /// <summary>Плитка</summary>
    public static string MenuViewTiles => Get(nameof(MenuViewTiles));

    /// <summary>Значки</summary>
    public static string MenuViewLargeIcons => Get(nameof(MenuViewLargeIcons));

    /// <summary>Эта папка ({0}) - {0} почему такой вид</summary>
    public static string MenuViewThisFolder => Get(nameof(MenuViewThisFolder));

    /// <summary>Закрепить этот вид за открытой папкой</summary>
    public static string MenuViewPinHint => Get(nameof(MenuViewPinHint));

    /// <summary>Автоматически</summary>
    public static string MenuViewAuto => Get(nameof(MenuViewAuto));

    /// <summary>Снять закрепление: галерея для снимков, иначе вид по умолчанию</summary>
    public static string MenuViewAutoHint => Get(nameof(MenuViewAutoHint));

    /// <summary>Сделать видом по умолчанию</summary>
    public static string MenuViewMakeDefault => Get(nameof(MenuViewMakeDefault));

    /// <summary>Для папок без закрепления; с открытой папки закрепление снимается</summary>
    public static string MenuViewMakeDefaultHint => Get(nameof(MenuViewMakeDefaultHint));

    /// <summary>закреплён</summary>
    public static string ViewReasonPinned => Get(nameof(ViewReasonPinned));

    /// <summary>авто: снимки</summary>
    public static string ViewReasonPictures => Get(nameof(ViewReasonPictures));

    /// <summary>по умолчанию</summary>
    public static string ViewReasonDefault => Get(nameof(ViewReasonDefault));

    /// <summary>Сортировка</summary>
    public static string MenuSortBy => Get(nameof(MenuSortBy));

    /// <summary>Имя</summary>
    public static string MenuSortName => Get(nameof(MenuSortName));

    /// <summary>Дата изменения</summary>
    public static string MenuSortDate => Get(nameof(MenuSortDate));

    /// <summary>Размер</summary>
    public static string MenuSortSize => Get(nameof(MenuSortSize));

    /// <summary>Тип</summary>
    public static string MenuSortType => Get(nameof(MenuSortType));

    /// <summary>По возрастанию</summary>
    public static string MenuSortAscending => Get(nameof(MenuSortAscending));

    /// <summary>Папки сверху</summary>
    public static string MenuSortFoldersFirst => Get(nameof(MenuSortFoldersFirst));

    /// <summary>Закрепить этот порядок за открытой папкой</summary>
    public static string MenuSortPinHint => Get(nameof(MenuSortPinHint));

    /// <summary>По умолчанию</summary>
    public static string MenuSortAuto => Get(nameof(MenuSortAuto));

    /// <summary>Снять закрепление: порядок по умолчанию</summary>
    public static string MenuSortAutoHint => Get(nameof(MenuSortAutoHint));

    /// <summary>Сделать сортировкой по умолчанию</summary>
    public static string MenuSortMakeDefault => Get(nameof(MenuSortMakeDefault));

    /// <summary>Для папок без закрепления; с открытой папки закрепление снимается</summary>
    public static string MenuSortMakeDefaultHint => Get(nameof(MenuSortMakeDefaultHint));

    /// <summary>Обновить</summary>
    public static string MenuRefresh => Get(nameof(MenuRefresh));

    /// <summary>Панель просмотра</summary>
    public static string MenuQuickPreview => Get(nameof(MenuQuickPreview));

    /// <summary>Панель папок</summary>
    public static string MenuFoldersPane => Get(nameof(MenuFoldersPane));

    /// <summary>Показать или скрыть панель папок (Ctrl+B)</summary>
    public static string NavToggleFolders => Get(nameof(NavToggleFolders));

    /// <summary>Настройки</summary>
    public static string MenuOptions => Get(nameof(MenuOptions));

    /// <summary>Обратная связь</summary>
    public static string MenuReportIssue => Get(nameof(MenuReportIssue));

    /// <summary>Откроет на GitHub форму — баг или пожелание</summary>
    public static string MenuReportIssueHint => Get(nameof(MenuReportIssueHint));

    /// <summary>Отладка</summary>
    public static string MenuDebug => Get(nameof(MenuDebug));

    /// <summary>Лог сеанса</summary>
    public static string MenuLogs => Get(nameof(MenuLogs));

    /// <summary>Открыть технический лог текущего сеанса</summary>
    public static string MenuLogsHint => Get(nameof(MenuLogsHint));

    /// <summary>Операция</summary>
    public static string MenuDebugOperation => Get(nameof(MenuDebugOperation));

    /// <summary>Поддельная операция: ничего не читает и не пишет, только показывает окно прогресса</summary>
    public static string MenuDebugOperationHint => Get(nameof(MenuDebugOperationHint));

    /// <summary>Ровно</summary>
    public static string MenuDebugOperationPlain => Get(nameof(MenuDebugOperationPlain));

    /// <summary>Ошибка на 4-м</summary>
    public static string MenuDebugOperationFails => Get(nameof(MenuDebugOperationFails));

    /// <summary>Отмена посреди</summary>
    public static string MenuDebugOperationCancels => Get(nameof(MenuDebugOperationCancels));

    /// <summary>Три сразу</summary>
    public static string MenuDebugOperationThree => Get(nameof(MenuDebugOperationThree));

    /// <summary>Маскировать камеру</summary>
    public static string MenuDebugMaskCamera => Get(nameof(MenuDebugMaskCamera));

    /// <summary>Вместо модели камеры в подписи просмотра — «Сапог»; для скриншотов, до конца сеанса</summary>
    public static string MenuDebugMaskCameraHint => Get(nameof(MenuDebugMaskCameraHint));

    /// <summary>Журнал действий за сеанс — открыть в текстовом просмотрщике</summary>
    public static string JournalTooltip => Get(nameof(JournalTooltip));

    /// <summary>Открыта папка: {0}</summary>
    public static string JournalOpenedFolder => Get(nameof(JournalOpenedFolder));

    /// <summary>Запущен Wander {0}</summary>
    public static string JournalAppStarted => Get(nameof(JournalAppStarted));

    /// <summary>{0} в {1} — {2}</summary>
    public static string JournalBatchHeadline => Get(nameof(JournalBatchHeadline));

    /// <summary>{0} — заменил прежний</summary>
    public static string JournalItemReplaced => Get(nameof(JournalItemReplaced));

    /// <summary>{0} → {1}</summary>
    public static string JournalItemRenamed => Get(nameof(JournalItemRenamed));

    /// <summary>{0} — пропущен</summary>
    public static string JournalItemSkipped => Get(nameof(JournalItemSkipped));

    /// <summary>{0} — отменён</summary>
    public static string JournalItemCancelled => Get(nameof(JournalItemCancelled));

    /// <summary>{0} — не получилось: {1}</summary>
    public static string JournalItemFailed => Get(nameof(JournalItemFailed));

    /// <summary>Открыт файл: {0}</summary>
    public static string JournalFileOpened => Get(nameof(JournalFileOpened));

    /// <summary>«Открыть с помощью»: {0}</summary>
    public static string JournalFileOpenWith => Get(nameof(JournalFileOpenWith));

    /// <summary>Открыта временная копия из архива: {0}</summary>
    public static string JournalArchiveCopyOpened => Get(nameof(JournalArchiveCopyOpened));

    /// <summary>Выход</summary>
    public static string MenuExit => Get(nameof(MenuExit));

    /// <summary>Имя</summary>
    public static string ColumnName => Get(nameof(ColumnName));

    /// <summary>Тип</summary>
    public static string ColumnType => Get(nameof(ColumnType));

    /// <summary>Размер</summary>
    public static string ColumnSize => Get(nameof(ColumnSize));

    /// <summary>Изменён</summary>
    public static string ColumnModified => Get(nameof(ColumnModified));

    /// <summary>Внутри</summary>
    public static string ColumnInside => Get(nameof(ColumnInside));

    /// <summary>спутник</summary>
    public static string DeleteTagCompanion => Get(nameof(DeleteTagCompanion));

    /// <summary>только чтение</summary>
    public static string DeleteTagReadOnly => Get(nameof(DeleteTagReadOnly));

    /// <summary>Копировать</summary>
    public static string ActionCopy => Get(nameof(ActionCopy));

    /// <summary>ОК</summary>
    public static string ActionOk => Get(nameof(ActionOk));

    /// <summary>Отмена</summary>
    public static string ActionCancel => Get(nameof(ActionCancel));

    /// <summary>Повторить</summary>
    public static string ActionRetry => Get(nameof(ActionRetry));

    /// <summary>В корзину</summary>
    public static string ActionRecycle => Get(nameof(ActionRecycle));

    /// <summary>Удалить</summary>
    public static string ActionDelete => Get(nameof(ActionDelete));

    /// <summary>Удалить безвозвратно</summary>
    public static string ActionDeleteForGood => Get(nameof(ActionDeleteForGood));

    /// <summary>Прервать</summary>
    public static string ActionAbort => Get(nameof(ActionAbort));

    /// <summary>Открыть с помощью</summary>
    public static string MenuCmdOpenSubmenu => Get(nameof(MenuCmdOpenSubmenu));

    /// <summary>Файл</summary>
    public static string MenuCmdFileSubmenu => Get(nameof(MenuCmdFileSubmenu));

    /// <summary>Открыть</summary>
    public static string MenuCmdOpen => Get(nameof(MenuCmdOpen));

    /// <summary>Выбрать приложение...</summary>
    public static string MenuCmdOpenWith => Get(nameof(MenuCmdOpenWith));

    /// <summary>Открыть в терминале</summary>
    public static string MenuCmdOpenInTerminal => Get(nameof(MenuCmdOpenInTerminal));

    /// <summary>Перейти к расположению</summary>
    public static string MenuCmdGoToLocation => Get(nameof(MenuCmdGoToLocation));

    /// <summary>Сравнить</summary>
    public static string MenuCmdCompare => Get(nameof(MenuCmdCompare));

    /// <summary>Вырезать</summary>
    public static string MenuCmdCut => Get(nameof(MenuCmdCut));

    /// <summary>Копировать</summary>
    public static string MenuCmdCopy => Get(nameof(MenuCmdCopy));

    /// <summary>Вставить</summary>
    public static string MenuCmdPaste => Get(nameof(MenuCmdPaste));

    /// <summary>Копировать путь</summary>
    public static string MenuCmdCopyPath => Get(nameof(MenuCmdCopyPath));

    /// <summary>Копировать имя</summary>
    public static string MenuCmdCopyName => Get(nameof(MenuCmdCopyName));

    /// <summary>Создать ярлык</summary>
    public static string MenuCmdCreateShortcut => Get(nameof(MenuCmdCreateShortcut));

    /// <summary>Переименовать</summary>
    public static string MenuCmdRename => Get(nameof(MenuCmdRename));

    /// <summary>Удалить</summary>
    public static string MenuCmdDelete => Get(nameof(MenuCmdDelete));

    /// <summary>Папка</summary>
    public static string MenuCmdNewFolder => Get(nameof(MenuCmdNewFolder));

    /// <summary>Восстановить</summary>
    public static string MenuCmdRestore => Get(nameof(MenuCmdRestore));

    /// <summary>Извлечь</summary>
    public static string MenuCmdEject => Get(nameof(MenuCmdEject));

    /// <summary>Свойства</summary>
    public static string MenuCmdProperties => Get(nameof(MenuCmdProperties));

    /// <summary>Применить</summary>
    public static string ActionApply => Get(nameof(ActionApply));

    /// <summary>Закладки</summary>
    public static string BookmarksHeader => Get(nameof(BookmarksHeader));

    /// <summary>Компьютер</summary>
    public static string ComputerHeader => Get(nameof(ComputerHeader));

    /// <summary>Свернуть / развернуть закладки</summary>
    public static string BookmarksToggleHint => Get(nameof(BookmarksToggleHint));

    /// <summary>Свернуть / развернуть «Компьютер»</summary>
    public static string ComputerToggleHint => Get(nameof(ComputerToggleHint));

    /// <summary>Диски — в списке файлов</summary>
    public static string ComputerOpenHint => Get(nameof(ComputerOpenHint));

    /// <summary>Свободно</summary>
    public static string ColumnFree => Get(nameof(ColumnFree));

    /// <summary>{0} свободно из {1}</summary>
    public static string VolumeFreeOf => Get(nameof(VolumeFreeOf));

    /// <summary>Убрать из закладок</summary>
    public static string BookmarksRemove => Get(nameof(BookmarksRemove));

    /// <summary>Закладка или папка?</summary>
    public static string BookmarkDeleteTitle => Get(nameof(BookmarkDeleteTitle));

    /// <summary>Убрать закладку «{0}» или удалить саму папку?  {1}</summary>
    public static string BookmarkDeleteMessage => Get(nameof(BookmarkDeleteMessage));

    /// <summary>Убрать закладку</summary>
    public static string BookmarkDeleteRemove => Get(nameof(BookmarkDeleteRemove));

    /// <summary>Удалить папку в корзину</summary>
    public static string BookmarkDeleteFolder => Get(nameof(BookmarkDeleteFolder));

    /// <summary>Удалить папку навсегда</summary>
    public static string BookmarkDeleteFolderForever => Get(nameof(BookmarkDeleteFolderForever));

    /// <summary>Закладка «{0}» убрана с панели. Вернуть — Настройки → Папки и закладки</summary>
    public static string BookmarkSwitchedOff => Get(nameof(BookmarkSwitchedOff));

    /// <summary>Переместить вверх</summary>
    public static string BookmarksMoveUp => Get(nameof(BookmarksMoveUp));

    /// <summary>Переместить вниз</summary>
    public static string BookmarksMoveDown => Get(nameof(BookmarksMoveDown));

    /// <summary>Указать расположение…</summary>
    public static string BookmarksLocate => Get(nameof(BookmarksLocate));

    /// <summary>Где теперь эта папка?</summary>
    public static string BookmarksLocateTitle => Get(nameof(BookmarksLocateTitle));

    /// <summary>Папка была удалена или недоступна</summary>
    public static string MissingFolderTitle => Get(nameof(MissingFolderTitle));

    /// <summary>Перетащите сюда папку, чтобы добавить её в закладки</summary>
    public static string BookmarksAddHint => Get(nameof(BookmarksAddHint));

    /// <summary>Действия с закладкой</summary>
    public static string BookmarksRowMenuHint => Get(nameof(BookmarksRowMenuHint));

    /// <summary>В закладки можно перетаскивать только папки.</summary>
    public static string BookmarksFoldersOnly => Get(nameof(BookmarksFoldersOnly));

    /// <summary>Загрузки</summary>
    public static string SpecialFolderDownloads => Get(nameof(SpecialFolderDownloads));

    /// <summary>Документы</summary>
    public static string SpecialFolderDocuments => Get(nameof(SpecialFolderDocuments));

    /// <summary>Изображения</summary>
    public static string SpecialFolderPictures => Get(nameof(SpecialFolderPictures));

    /// <summary>Корзина</summary>
    public static string SpecialFolderRecycleBin => Get(nameof(SpecialFolderRecycleBin));

    /// <summary>Галерея</summary>
    public static string MenuViewGallery => Get(nameof(MenuViewGallery));

    /// <summary>Оценка</summary>
    public static string MenuSortRating => Get(nameof(MenuSortRating));

    /// <summary>Оценка</summary>
    public static string ColumnRating => Get(nameof(ColumnRating));

    /// <summary>Подогнать ширину столбца</summary>
    public static string ColumnsFit => Get(nameof(ColumnsFit));

    /// <summary>Подогнать ширину всех столбцов</summary>
    public static string ColumnsFitAll => Get(nameof(ColumnsFitAll));

    /// <summary>«Имя» занимает свободное место</summary>
    public static string ColumnsNameFills => Get(nameof(ColumnsNameFills));

    /// <summary>Звук</summary>
    public static string ColumnSound => Get(nameof(ColumnSound));

    /// <summary>Светлый</summary>
    public static string GalleryBackgroundLight => Get(nameof(GalleryBackgroundLight));

    /// <summary>Серый</summary>
    public static string GalleryBackgroundGrey => Get(nameof(GalleryBackgroundGrey));

    /// <summary>Тёмный</summary>
    public static string GalleryBackgroundDark => Get(nameof(GalleryBackgroundDark));

    /// <summary>Папка</summary>
    public static string ColumnFolder => Get(nameof(ColumnFolder));

    /// <summary>Совпадение</summary>
    public static string ColumnMatch => Get(nameof(ColumnMatch));

    /// <summary>О Wander</summary>
    public static string MenuAbout => Get(nameof(MenuAbout));

    /// <summary>Помощь</summary>
    public static string MenuHelp => Get(nameof(MenuHelp));

    /// <summary>Откроет руководство в браузере: что умеет Wander и какие есть хоткеи</summary>
    public static string MenuHelpHint => Get(nameof(MenuHelpHint));

    /// <summary>Версия {0}</summary>
    public static string MenuVersion => Get(nameof(MenuVersion));

    /// <summary>Создать</summary>
    public static string MenuCmdNewSubmenu => Get(nameof(MenuCmdNewSubmenu));

    /// <summary>Рабочий стол</summary>
    public static string SpecialFolderDesktop => Get(nameof(SpecialFolderDesktop));

    /// <summary>Музыка</summary>
    public static string SpecialFolderMusic => Get(nameof(SpecialFolderMusic));

    /// <summary>Видео</summary>
    public static string SpecialFolderVideos => Get(nameof(SpecialFolderVideos));

    /// <summary>Открыта временная копия с устройства: {0}</summary>
    public static string JournalDeviceCopyOpened => Get(nameof(JournalDeviceCopyOpened));

    /// <summary>Переименовать закладку…</summary>
    public static string BookmarksRename => Get(nameof(BookmarksRename));

    /// <summary>Название закладки</summary>
    public static string BookmarksRenameTitle => Get(nameof(BookmarksRenameTitle));

    /// <summary>Как закладка называется в панели (пустое — имя папки):</summary>
    public static string BookmarksRenameLabel => Get(nameof(BookmarksRenameLabel));

    /// <summary>Управление закладками</summary>
    public static string BookmarksOpenHint => Get(nameof(BookmarksOpenHint));

    /// <summary>Показывать в панели</summary>
    public static string BookmarksShownHint => Get(nameof(BookmarksShownHint));

    /// <summary>устройство не подключено</summary>
    public static string BookmarksStateDeviceAway => Get(nameof(BookmarksStateDeviceAway));

    /// <summary>папка не найдена</summary>
    public static string BookmarksStateGone => Get(nameof(BookmarksStateGone));

    /// <summary>Выделить пины</summary>
    public static string MenuCmdSelectPinned => Get(nameof(MenuCmdSelectPinned));
}
