namespace Wander.App.Resources;

/// <summary>
/// Справочник горячих клавиш.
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
    /// <summary>Навигация</summary>
    public static string HotkeyGroupNavigation => Get(nameof(HotkeyGroupNavigation));

    /// <summary>Назад</summary>
    public static string HotkeyBack => Get(nameof(HotkeyBack));

    /// <summary>Вперёд</summary>
    public static string HotkeyForward => Get(nameof(HotkeyForward));

    /// <summary>На уровень вверх</summary>
    public static string HotkeyUp => Get(nameof(HotkeyUp));

    /// <summary>На уровень вверх</summary>
    public static string HotkeyUpBackspace => Get(nameof(HotkeyUpBackspace));

    /// <summary>Открыть выбранное: папку — войти, файл — программой по умолчанию</summary>
    public static string HotkeyOpen => Get(nameof(HotkeyOpen));

    /// <summary>Правка пути в адресной строке, текст выделяется целиком</summary>
    public static string HotkeyAddressBar => Get(nameof(HotkeyAddressBar));

    /// <summary>Список последних посещённых папок</summary>
    public static string HotkeyRecent => Get(nameof(HotkeyRecent));

    /// <summary>Перейти по введённому пути</summary>
    public static string HotkeyAddressGo => Get(nameof(HotkeyAddressGo));

    /// <summary>Отменить правку и вернуть клавиатуру к файлам</summary>
    public static string HotkeyAddressCancel => Get(nameof(HotkeyAddressCancel));

    /// <summary>Обновить содержимое папки</summary>
    public static string HotkeyRefresh => Get(nameof(HotkeyRefresh));

    /// <summary>Перемещение по окну</summary>
    public static string HotkeyGroupPanes => Get(nameof(HotkeyGroupPanes));

    /// <summary>Следующая / предыдущая область окна</summary>
    public static string HotkeyNextPane => Get(nameof(HotkeyNextPane));

    /// <summary>К файлам</summary>
    public static string HotkeyToList => Get(nameof(HotkeyToList));

    /// <summary>В панель просмотра: текст, документ, плеер; ещё раз — во вторую половину пары</summary>
    public static string HotkeyToPreview => Get(nameof(HotkeyToPreview));

    /// <summary>Вернуть клавиатуру к файлам</summary>
    public static string HotkeyPreviewEscape => Get(nameof(HotkeyPreviewEscape));

    /// <summary>Байты в панели просмотра: перейти к смещению</summary>
    public static string HotkeyHexGoTo => Get(nameof(HotkeyHexGoTo));

    /// <summary>В текущую панель папок, на открытую папку. Повторное нажатие — в другую панель (закладки ↔ компьютер)</summary>
    public static string HotkeyToTree => Get(nameof(HotkeyToTree));

    /// <summary>Показать текущую папку в дереве и встать на неё</summary>
    public static string HotkeyRevealInTree => Get(nameof(HotkeyRevealInTree));

    /// <summary>Показать или убрать панель просмотра</summary>
    public static string HotkeyTogglePreview => Get(nameof(HotkeyTogglePreview));

    /// <summary>Показать или убрать панель папок (закладки и компьютер)</summary>
    public static string HotkeyToggleFolders => Get(nameof(HotkeyToggleFolders));

    /// <summary>Цветная метка выделенным файлам; та же ещё раз — снять, 0 — снять</summary>
    public static string HotkeyColorInGallery => Get(nameof(HotkeyColorInGallery));

    /// <summary>Свернуть или раскрыть ветку</summary>
    public static string HotkeyTreeExpand => Get(nameof(HotkeyTreeExpand));

    /// <summary>Перейти в папку под курсором</summary>
    public static string HotkeyTreeEnter => Get(nameof(HotkeyTreeEnter));

    /// <summary>Вернуть клавиатуру к файлам</summary>
    public static string HotkeyTreeEscape => Get(nameof(HotkeyTreeEscape));

    /// <summary>Переименовать папку под курсором</summary>
    public static string HotkeyTreeRename => Get(nameof(HotkeyTreeRename));

    /// <summary>Файловые операции</summary>
    public static string HotkeyGroupFileOps => Get(nameof(HotkeyGroupFileOps));

    /// <summary>Копировать</summary>
    public static string HotkeyCopy => Get(nameof(HotkeyCopy));

    /// <summary>Копировать полный путь в буфер обмена</summary>
    public static string HotkeyCopyPath => Get(nameof(HotkeyCopyPath));

    /// <summary>Вырезать</summary>
    public static string HotkeyCut => Get(nameof(HotkeyCut));

    /// <summary>Вставить</summary>
    public static string HotkeyPaste => Get(nameof(HotkeyPaste));

    /// <summary>Удалить в корзину</summary>
    public static string HotkeyDelete => Get(nameof(HotkeyDelete));

    /// <summary>Удалить безвозвратно: всегда спрашивает, не откатывается</summary>
    public static string HotkeyDeleteForever => Get(nameof(HotkeyDeleteForever));

    /// <summary>Переименовать на месте (Enter — применить, Esc — отменить); два и более — группой, в своём окне</summary>
    public static string HotkeyRename => Get(nameof(HotkeyRename));

    /// <summary>Создать папку</summary>
    public static string HotkeyNewFolder => Get(nameof(HotkeyNewFolder));

    /// <summary>Отменить последнюю операцию</summary>
    public static string HotkeyUndo => Get(nameof(HotkeyUndo));

    /// <summary>Выделение и поиск</summary>
    public static string HotkeyGroupSearch => Get(nameof(HotkeyGroupSearch));

    /// <summary>Выделить всё</summary>
    public static string HotkeySelectAll => Get(nameof(HotkeySelectAll));

    /// <summary>Поле поиска над файлами</summary>
    public static string HotkeyFilter => Get(nameof(HotkeyFilter));

    /// <summary>Следующее / предыдущее совпадение в панели просмотра; после последнего — следующий найденный файл</summary>
    public static string HotkeyFindNext => Get(nameof(HotkeyFindNext));

    /// <summary>Открыть окно поиска</summary>
    public static string HotkeySearchWindow => Get(nameof(HotkeySearchWindow));

    /// <summary>Искать сразу, не дожидаясь паузы и не считая символы</summary>
    public static string HotkeySearchNow => Get(nameof(HotkeySearchNow));

    /// <summary>Закрыть окно и вернуть клавиатуру к файлам</summary>
    public static string HotkeySearchClose => Get(nameof(HotkeySearchClose));

    /// <summary>Одним нажатием: остановить и сбросить поиск, вернуть клавиатуру к файлам</summary>
    public static string HotkeyFilterEscape => Get(nameof(HotkeyFilterEscape));

    /// <summary>Повторить поиск</summary>
    public static string HotkeySearchRepeat => Get(nameof(HotkeySearchRepeat));

    /// <summary>Снять выделение</summary>
    public static string HotkeyClearSelection => Get(nameof(HotkeyClearSelection));

    /// <summary>Перейти к файлу, имя которого с них начинается. Пауза в секунду начинает набор заново, повтор той же буквы перебирает файлы на неё</summary>
    public static string HotkeyTypeAhead => Get(nameof(HotkeyTypeAhead));

    /// <summary>Обычное перемещение, плюс переходы через край строки: → справа — на следующую строку, ← слева — на предыдущую, ↑ в верхней — к первому файлу, ↓ в нижней — к последнему. С Shift выделение растягивается</summary>
    public static string HotkeyGridArrows => Get(nameof(HotkeyGridArrows));

    /// <summary>Свойства выбранного</summary>
    public static string HotkeyProperties => Get(nameof(HotkeyProperties));

    /// <summary>Вид</summary>
    public static string HotkeyGroupView => Get(nameof(HotkeyGroupView));

    /// <summary>Галерея</summary>
    public static string HotkeyViewGallery => Get(nameof(HotkeyViewGallery));

    /// <summary>Оценка выделенным файлам, 0 — снять</summary>
    public static string HotkeyRateInGallery => Get(nameof(HotkeyRateInGallery));

    /// <summary>Значки</summary>
    public static string HotkeyViewLargeIcons => Get(nameof(HotkeyViewLargeIcons));

    /// <summary>Таблица</summary>
    public static string HotkeyViewDetails => Get(nameof(HotkeyViewDetails));

    /// <summary>Плитка</summary>
    public static string HotkeyViewTiles => Get(nameof(HotkeyViewTiles));

    /// <summary>Полный экран</summary>
    public static string HotkeyGroupFullscreen => Get(nameof(HotkeyGroupFullscreen));

    /// <summary>Следующий снимок</summary>
    public static string HotkeyFullscreenNext => Get(nameof(HotkeyFullscreenNext));

    /// <summary>Предыдущий снимок</summary>
    public static string HotkeyFullscreenPrevious => Get(nameof(HotkeyFullscreenPrevious));

    /// <summary>Первый / последний снимок</summary>
    public static string HotkeyFullscreenEnds => Get(nameof(HotkeyFullscreenEnds));

    /// <summary>Соседний снимок справа — экран делится; дальше листают правый</summary>
    public static string HotkeyFullscreenSide => Get(nameof(HotkeyFullscreenSide));

    /// <summary>Оставить на экране левый / правый</summary>
    public static string HotkeyFullscreenKeepSide => Get(nameof(HotkeyFullscreenKeepSide));

    /// <summary>Оценка и метка снимку; из двух — тому, что под мышью</summary>
    public static string HotkeyFullscreenRate => Get(nameof(HotkeyFullscreenRate));

    /// <summary>Снимок в корзину / навсегда, дальше — следующий</summary>
    public static string HotkeyFullscreenDelete => Get(nameof(HotkeyFullscreenDelete));

    /// <summary>Кадр без подсветки хелперов</summary>
    public static string HotkeyFullscreenPeek => Get(nameof(HotkeyFullscreenPeek));

    /// <summary>Отменить оценку или удаление</summary>
    public static string HotkeyFullscreenUndo => Get(nameof(HotkeyFullscreenUndo));
    public static string HotkeyFullscreenCopy => Get(nameof(HotkeyFullscreenCopy));

    /// <summary>Лупа 1:1 без кнопки — под мышью, при спрятанном указателе — на резком месте или точке AF (настройка); ещё раз — снять</summary>
    public static string HotkeyFullscreenZoom => Get(nameof(HotkeyFullscreenZoom));

    /// <summary>Закрыть</summary>
    public static string HotkeyFullscreenClose => Get(nameof(HotkeyFullscreenClose));

    /// <summary>Окно настроек</summary>
    public static string HotkeyGroupSettings => Get(nameof(HotkeyGroupSettings));

    /// <summary>Справка по открытой странице настроек</summary>
    public static string HotkeySettingsGuide => Get(nameof(HotkeySettingsGuide));

    /// <summary>Enter в адресной строке</summary>
    public static string HotkeyGestureAddressGo => Get(nameof(HotkeyGestureAddressGo));

    /// <summary>Esc в адресной строке</summary>
    public static string HotkeyGestureAddressCancel => Get(nameof(HotkeyGestureAddressCancel));

    /// <summary>Esc в панели просмотра</summary>
    public static string HotkeyGesturePreviewEscape => Get(nameof(HotkeyGesturePreviewEscape));

    /// <summary>← / → в дереве</summary>
    public static string HotkeyGestureTreeExpand => Get(nameof(HotkeyGestureTreeExpand));

    /// <summary>Enter в дереве</summary>
    public static string HotkeyGestureTreeEnter => Get(nameof(HotkeyGestureTreeEnter));

    /// <summary>Esc в дереве</summary>
    public static string HotkeyGestureTreeEscape => Get(nameof(HotkeyGestureTreeEscape));

    /// <summary>F2 в дереве</summary>
    public static string HotkeyGestureTreeRename => Get(nameof(HotkeyGestureTreeRename));

    /// <summary>Enter в окне поиска</summary>
    public static string HotkeyGestureSearchNow => Get(nameof(HotkeyGestureSearchNow));

    /// <summary>Esc в окне поиска</summary>
    public static string HotkeyGestureSearchClose => Get(nameof(HotkeyGestureSearchClose));

    /// <summary>Esc в поле поиска</summary>
    public static string HotkeyGestureFilterEscape => Get(nameof(HotkeyGestureFilterEscape));

    /// <summary>F5 на результатах поиска</summary>
    public static string HotkeyGestureSearchRepeat => Get(nameof(HotkeyGestureSearchRepeat));

    /// <summary>Esc среди файлов</summary>
    public static string HotkeyGestureClearSelection => Get(nameof(HotkeyGestureClearSelection));

    /// <summary>Буквы среди файлов</summary>
    public static string HotkeyGestureTypeAhead => Get(nameof(HotkeyGestureTypeAhead));

    /// <summary>Стрелки в плитке и значках</summary>
    public static string HotkeyGestureGridArrows => Get(nameof(HotkeyGestureGridArrows));

    /// <summary>0–5 в галерее</summary>
    public static string HotkeyGestureRateInGallery => Get(nameof(HotkeyGestureRateInGallery));

    /// <summary>Shift + 0–5 в галерее</summary>
    public static string HotkeyGestureColorInGallery => Get(nameof(HotkeyGestureColorInGallery));

    /// <summary>Shift + стрелки</summary>
    public static string HotkeyGestureFullscreenSide => Get(nameof(HotkeyGestureFullscreenSide));

    /// <summary>← / → на двух</summary>
    public static string HotkeyGestureFullscreenKeepSide => Get(nameof(HotkeyGestureFullscreenKeepSide));

    /// <summary>Alt (держать)</summary>
    public static string HotkeyGestureFullscreenPeek => Get(nameof(HotkeyGestureFullscreenPeek));

    /// <summary>\ — или выбранная в настройках</summary>
    public static string HotkeyGesturePin => Get(nameof(HotkeyGesturePin));

    /// <summary>Поставить или снять пин выделенным файлам</summary>
    public static string HotkeyPin => Get(nameof(HotkeyPin));

    /// <summary>Shift + клавиша пина (кроме Insert)</summary>
    public static string HotkeyGesturePinsOnly => Get(nameof(HotkeyGesturePinsOnly));

    /// <summary>Только пины: включить или выключить</summary>
    public static string HotkeyPinsOnly => Get(nameof(HotkeyPinsOnly));
}
