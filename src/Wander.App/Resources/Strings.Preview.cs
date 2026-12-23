namespace Wander.App.Resources;

/// <summary>
/// Панель просмотра и поиск.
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
    /// <summary>Выберите файл для просмотра</summary>
    public static string PreviewSelectFile => Get(nameof(PreviewSelectFile));

    /// <summary>Для этого файла просмотр недоступен</summary>
    public static string PreviewUnsupported => Get(nameof(PreviewUnsupported));

    /// <summary>Чтобы открыть {0}, Windows нужно бесплатное дополнение «{1}» из Microsoft Store</summary>
    public static string PreviewNeedsCodec => Get(nameof(PreviewNeedsCodec));

    /// <summary>Чтобы воспроизвести {0}, Windows нужно бесплатное дополнение «{1}» из Microsoft Store</summary>
    public static string PreviewMediaNeedsCodec => Get(nameof(PreviewMediaNeedsCodec));

    /// <summary>Расширения для изображений HEIF</summary>
    public static string PreviewStoreHeif => Get(nameof(PreviewStoreHeif));

    /// <summary>Расширение для видео AV1</summary>
    public static string PreviewStoreAv1 => Get(nameof(PreviewStoreAv1));

    /// <summary>Расширение для изображений JPEG XL</summary>
    public static string PreviewStoreJpegXl => Get(nameof(PreviewStoreJpegXl));

    /// <summary>Расширение для изображений WebP</summary>
    public static string PreviewStoreWebp => Get(nameof(PreviewStoreWebp));

    /// <summary>Расширение для необработанных изображений</summary>
    public static string PreviewStoreRaw => Get(nameof(PreviewStoreRaw));

    /// <summary>Расширения для VP9-видео</summary>
    public static string PreviewStoreVp9 => Get(nameof(PreviewStoreVp9));

    /// <summary>Расширение для видео MPEG-2</summary>
    public static string PreviewStoreMpeg2 => Get(nameof(PreviewStoreMpeg2));

    /// <summary>Расширения для интернет-мультимедиа</summary>
    public static string PreviewStoreWebMedia => Get(nameof(PreviewStoreWebMedia));

    /// <summary>Снимки HEIC сжаты кодеком HEVC: Windows нужно дополнение «Расширения для видео HEVC» из Microsoft Store — платное, на многих компьютерах оно уже стоит от производителя</summary>
    public static string PreviewNeedsHevc => Get(nameof(PreviewNeedsHevc));

    /// <summary>Видео сжато кодеком HEVC: чтобы его воспроизвести, Windows нужно дополнение «Расширения для видео HEVC» из Microsoft Store — платное, на многих компьютерах оно уже стоит от производителя</summary>
    public static string PreviewVideoNeedsHevc => Get(nameof(PreviewVideoNeedsHevc));

    /// <summary>Съешь же ещё этих мягких французских булок, да выпей чаю</summary>
    public static string PreviewFontSample => Get(nameof(PreviewFontSample));

    /// <summary>Начертание</summary>
    public static string PreviewFontFace => Get(nameof(PreviewFontFace));

    /// <summary>Версия</summary>
    public static string PreviewFontVersion => Get(nameof(PreviewFontVersion));

    /// <summary>Автор</summary>
    public static string PreviewFontMaker => Get(nameof(PreviewFontMaker));

    /// <summary>Глифов</summary>
    public static string PreviewFontGlyphs => Get(nameof(PreviewFontGlyphs));

    /// <summary>Начертаний</summary>
    public static string PreviewFontFaces => Get(nameof(PreviewFontFaces));

    /// <summary>Права</summary>
    public static string PreviewFontCopyright => Get(nameof(PreviewFontCopyright));

    /// <summary>Windows не может воспроизвести этот файл: нет нужного декодера, или файл повреждён</summary>
    public static string PreviewMediaUnplayable => Get(nameof(PreviewMediaUnplayable));

    /// <summary>Windows не может воспроизвести этот файл: нет декодера {0}, или файл повреждён</summary>
    public static string PreviewMediaUnplayableCodec => Get(nameof(PreviewMediaUnplayableCodec));

    /// <summary>Открыть в Microsoft Store</summary>
    public static string PreviewOpenStore => Get(nameof(PreviewOpenStore));

    /// <summary>Файл занят другой программой — прочитать его нельзя</summary>
    public static string PreviewFileLocked => Get(nameof(PreviewFileLocked));

    /// <summary>Файл занят: его держит {0} — прочитать нельзя, пока программа его не отпустит</summary>
    public static string PreviewFileLockedBy => Get(nameof(PreviewFileLockedBy));

    /// <summary>Анализ содержимого</summary>
    public static string PreviewCounting => Get(nameof(PreviewCounting));

    /// <summary>{0:N0} файлов, {1:N0} папок - {2}</summary>
    public static string PreviewFolderHeadline => Get(nameof(PreviewFolderHeadline));

    /// <summary>Слишком глубокая вложенность — вглубь пройдено не всё, числа неполные</summary>
    public static string PreviewFolderTruncated => Get(nameof(PreviewFolderTruncated));

    /// <summary>{0:N0} шт.</summary>
    public static string PreviewFolderTypeCount => Get(nameof(PreviewFolderTypeCount));

    /// <summary>Что внутри</summary>
    public static string PreviewFolderTypes => Get(nameof(PreviewFolderTypes));

    /// <summary>Папки</summary>
    public static string PreviewFolderSubfolders => Get(nameof(PreviewFolderSubfolders));

    /// <summary>Папка пуста</summary>
    public static string PreviewFolderEmpty => Get(nameof(PreviewFolderEmpty));

    /// <summary>Найдено в {0}</summary>
    public static string PreviewResultsTitle => Get(nameof(PreviewResultsTitle));

    /// <summary>Ничего не найдено</summary>
    public static string PreviewResultsEmpty => Get(nameof(PreviewResultsEmpty));

    /// <summary>{0:N0} файлов – {1}</summary>
    public static string PreviewInsideHeadline => Get(nameof(PreviewInsideHeadline));

    /// <summary>1 файл – {0}</summary>
    public static string PreviewInsideHeadlineOne => Get(nameof(PreviewInsideHeadlineOne));

    /// <summary>{0:N0} шрифтов – {1}</summary>
    public static string PreviewFontsHeadline => Get(nameof(PreviewFontsHeadline));

    /// <summary>и {0:N0} других файлов</summary>
    public static string PreviewFontsOthers => Get(nameof(PreviewFontsOthers));

    /// <summary>Ещё {0:N0}…</summary>
    public static string PreviewFontsMore => Get(nameof(PreviewFontsMore));

    /// <summary>Свой текст</summary>
    public static string PreviewFontSampleHint => Get(nameof(PreviewFontSampleHint));

    /// <summary>Кегль: {0:N0}</summary>
    public static string PreviewFontSizeHint => Get(nameof(PreviewFontSizeHint));

    /// <summary>Показаны {0:N0} лучших по оценке из {1:N0}</summary>
    public static string PreviewInsideMore => Get(nameof(PreviewInsideMore));

    /// <summary>…</summary>
    public static string PreviewInsideMoreMark => Get(nameof(PreviewInsideMoreMark));

    /// <summary>Архив: {0:N0} файлов, {1:N0} папок - {2}</summary>
    public static string PreviewArchiveHeadline => Get(nameof(PreviewArchiveHeadline));

    /// <summary>В архиве: {0:N0} файлов, {1:N0} папок</summary>
    public static string PreviewArchiveFolderHeadline => Get(nameof(PreviewArchiveFolderHeadline));

    /// <summary>{0:N0} файлов, {1:N0} папок - {2} (архив {3})</summary>
    public static string PreviewZipHeadline => Get(nameof(PreviewZipHeadline));

    /// <summary>и ещё {0:N0}</summary>
    public static string PreviewArchiveMore => Get(nameof(PreviewArchiveMore));

    /// <summary>Архив пуст или защищён паролем</summary>
    public static string PreviewArchiveEmpty => Get(nameof(PreviewArchiveEmpty));

    /// <summary>Архив повреждён или защищён</summary>
    public static string PreviewArchiveBroken => Get(nameof(PreviewArchiveBroken));

    /// <summary>Скопировать GUID</summary>
    public static string PreviewCopyGuid => Get(nameof(PreviewCopyGuid));

    /// <summary>Полный кадр RAW</summary>
    public static string PreviewRawToggle => Get(nameof(PreviewRawToggle));

    /// <summary>Идёт: {0}</summary>
    public static string PreviewWorkRunning => Get(nameof(PreviewWorkRunning));

    /// <summary>В очереди: {0}</summary>
    public static string PreviewWorkQueued => Get(nameof(PreviewWorkQueued));

    /// <summary>Показать полный кадр RAW вместо встроенного превью …</summary>
    public static string PreviewRawToggleHint => Get(nameof(PreviewRawToggleHint));

    /// <summary>&lt;/&gt;</summary>
    public static string PreviewSvgSourceToggle => Get(nameof(PreviewSvgSourceToggle));

    /// <summary>Показать разметку SVG вместо картинки — и обратно</summary>
    public static string PreviewSvgSourceHint => Get(nameof(PreviewSvgSourceHint));

    /// <summary>Показать текст файла вместо таблицы — и обратно</summary>
    public static string PreviewTableSourceHint => Get(nameof(PreviewTableSourceHint));

    /// <summary>0x</summary>
    public static string PreviewHexToggle => Get(nameof(PreviewHexToggle));

    /// <summary>Показать байты файла в hex — и обратно</summary>
    public static string PreviewHexToggleHint => Get(nameof(PreviewHexToggleHint));

    /// <summary>Копировать байты как hex (Ctrl+C)</summary>
    public static string PreviewHexCopyHex => Get(nameof(PreviewHexCopyHex));

    /// <summary>Копировать как текст</summary>
    public static string PreviewHexCopyText => Get(nameof(PreviewHexCopyText));

    /// <summary>Перейти к смещению, в hex (Ctrl+G)</summary>
    public static string PreviewHexGoTo => Get(nameof(PreviewHexGoTo));

    /// <summary>выделено {0} Б</summary>
    public static string PreviewHexSelected => Get(nameof(PreviewHexSelected));

    /// <summary>нет такого смещения</summary>
    public static string PreviewHexNoOffset => Get(nameof(PreviewHexNoOffset));

    /// <summary>Показано строк: {0:N0} из {1:N0}</summary>
    public static string PreviewTableRowsOf => Get(nameof(PreviewTableRowsOf));

    /// <summary>Показано строк: {0:N0}, дальше не читалось</summary>
    public static string PreviewTableRowsMore => Get(nameof(PreviewTableRowsMore));

    /// <summary>Лист пуст</summary>
    public static string PreviewTableEmpty => Get(nameof(PreviewTableEmpty));

    /// <summary>Оценка, пишется в {0}</summary>
    public static string PreviewRatingWrittenTo => Get(nameof(PreviewRatingWrittenTo));

    /// <summary>Показано начало книги — дальше не разбиралось</summary>
    public static string PreviewBookTruncated => Get(nameof(PreviewBookTruncated));

    /// <summary>Ярлык на:</summary>
    public static string PreviewLinkTarget => Get(nameof(PreviewLinkTarget));

    /// <summary>Перейти к оригиналу</summary>
    public static string PreviewGoToTarget => Get(nameof(PreviewGoToTarget));

    /// <summary>Открыть папку с оригиналом и выделить его</summary>
    public static string PreviewGoToTargetHint => Get(nameof(PreviewGoToTargetHint));

    /// <summary>Оригинал не найден — ярлык ведёт в никуда</summary>
    public static string PreviewLinkBroken => Get(nameof(PreviewLinkBroken));

    /// <summary>Ярлык ведёт в сеть — панель туда не ходит</summary>
    public static string PreviewLinkOnNetwork => Get(nameof(PreviewLinkOnNetwork));

    /// <summary>Занято {0} из {1}</summary>
    public static string PreviewVolumeUsage => Get(nameof(PreviewVolumeUsage));

    /// <summary>Свободно {0}</summary>
    public static string PreviewVolumeFree => Get(nameof(PreviewVolumeFree));

    /// <summary>Устройство не готово</summary>
    public static string PreviewVolumeNotReady => Get(nameof(PreviewVolumeNotReady));

    /// <summary>{0} %</summary>
    public static string PreviewZoomLevel => Get(nameof(PreviewZoomLevel));

    /// <summary>Поиск по имени/содержимому: имя, имя /тип, имя:текст (Ctrl+F). Окно поиска — Ctrl+Shift+F. Esc — сбросить</summary>
    public static string SearchHint => Get(nameof(SearchHint));

    /// <summary>Поиск по имени/содержимому</summary>
    public static string SearchPlaceholder => Get(nameof(SearchPlaceholder));


    /// <summary>Воспроизведение / пауза (Пробел)</summary>
    public static string PreviewPlayPause => Get(nameof(PreviewPlayPause));

    /// <summary>Повторять. Для роликов короче трёх секунд включается сам</summary>
    public static string PreviewRepeat => Get(nameof(PreviewRepeat));

    /// <summary>Громкость — одна для всех файлов</summary>
    public static string PreviewVolume => Get(nameof(PreviewVolume));

    /// <summary>Оценки пока нет. Щелчок по звезде создаст файл рядом со снимком — с подтверждением.</summary>
    public static string PreviewRatingUnsaved => Get(nameof(PreviewRatingUnsaved));

    /// <summary>Оценка из самого снимка — её поставила камера. Щелчок по звезде создаст рядом файл с новой оценкой — с подтверждением; снимок не меняется.</summary>
    public static string PreviewRatingInPhoto => Get(nameof(PreviewRatingInPhoto));

    /// <summary>Окно поиска (Ctrl+Shift+F)</summary>
    public static string SearchOptions => Get(nameof(SearchOptions));

    /// <summary>Искать в подпапках</summary>
    public static string SearchScopeSubfolders => Get(nameof(SearchScopeSubfolders));

    /// <summary>Отбор по данным съёмки — iso800, f/2.8, …</summary>
    public static string SearchShotHint => Get(nameof(SearchShotHint));

    /// <summary>Остановить поиск</summary>
    public static string SearchStop => Get(nameof(SearchStop));

    /// <summary>Очистить поиск</summary>
    public static string SearchClear => Get(nameof(SearchClear));

    /// <summary>«{0}» с текстом «{1}»</summary>
    public static string SearchDescriptionBoth => Get(nameof(SearchDescriptionBoth));

    /// <summary>текст «{0}»</summary>
    public static string SearchDescriptionText => Get(nameof(SearchDescriptionText));

    /// <summary>«{0}»</summary>
    public static string SearchDescriptionName => Get(nameof(SearchDescriptionName));

    /// <summary>Поиск</summary>
    public static string SearchWindowTitle => Get(nameof(SearchWindowTitle));

    /// <summary>Имя</summary>
    public static string SearchFieldName => Get(nameof(SearchFieldName));

    /// <summary>Часть имени, либо маска с * и ?: *.cs;*.xaml. Пусто — любое имя</summary>
    public static string SearchFieldNameHint => Get(nameof(SearchFieldNameHint));

    /// <summary>Текст</summary>
    public static string SearchFieldText => Get(nameof(SearchFieldText));

    /// <summary>Текст внутри файлов. Пусто — искать только по имени; оба поля заполнены — оба условия должны совпасть</summary>
    public static string SearchFieldTextHint => Get(nameof(SearchFieldTextHint));

    /// <summary>Искать и в двоичных файлах</summary>
    public static string SearchBinaries => Get(nameof(SearchBinaries));

    /// <summary>Побайтовый поиск в файлах, которые не являются текстом (exe, dll, ресурсы). Только латиница и цифры: в двоичном файле нечего декодировать, и угадывать кодировку было бы обманом</summary>
    public static string SearchBinariesHint => Get(nameof(SearchBinariesHint));

    /// <summary>Искать</summary>
    public static string SearchRun => Get(nameof(SearchRun));

    /// <summary>Папка</summary>
    public static string SearchFieldFolder => Get(nameof(SearchFieldFolder));

    /// <summary>Тип</summary>
    public static string SearchFieldType => Get(nameof(SearchFieldType));

    /// <summary>В поле над списком — после косой черты: /img, /doc, отпуск /vid</summary>
    public static string SearchFieldTypeHint => Get(nameof(SearchFieldTypeHint));

    /// <summary>… показано начало файла, всего {0}</summary>
    public static string PreviewClipped => Get(nameof(PreviewClipped));

    /// <summary>{0} кбит/с</summary>
    public static string PreviewAudioBitrate => Get(nameof(PreviewAudioBitrate));

    /// <summary>{0:0.#} кГц</summary>
    public static string PreviewAudioSampleRate => Get(nameof(PreviewAudioSampleRate));

    /// <summary>{0:N0} треугольников, {1:N0} вершин</summary>
    public static string PreviewModelDetail => Get(nameof(PreviewModelDetail));

    /// <summary>и ещё {0}</summary>
    public static string PreviewRatingOthers => Get(nameof(PreviewRatingOthers));

    /// <summary>Звёзды и метка ставятся всему выделению: этому файлу и ещё {0}. Цифры и Shift+цифры в галерее делают то же.</summary>
    public static string PreviewRatingOthersHint => Get(nameof(PreviewRatingOthersHint));

    /// <summary>Фокус-пикинг: чёткие грани по полному кадру - где резко. Alt - без подсветки</summary>
    public static string HelperFocusTip => Get(nameof(HelperFocusTip));

    /// <summary>Резкость 0-100 по середине кадра: у кнопок и на миниатюрах галереи</summary>
    public static string HelperSharpTip => Get(nameof(HelperSharpTip));

    /// <summary>Клиппинг: пересветы цветом канала, недосвет синим. Alt - без подсветки</summary>
    public static string HelperClipTip => Get(nameof(HelperClipTip));

    /// <summary>Гистограмма по каналам; стрелки - пересвет и недосвет</summary>
    public static string HelperHistTip => Get(nameof(HelperHistTip));

    /// <summary>Свет: тени и блик - виден объём даже у тёмной модели. Выключено - цвет как есть, без теней</summary>
    public static string ModelLightTip => Get(nameof(ModelLightTip));

    /// <summary>Цвет и текстура из файла. Выключено - серая глина: виден объём любой модели</summary>
    public static string ModelTextureTip => Get(nameof(ModelTextureTip));

    /// <summary>Сетка: рёбра треугольников поверх модели (до 150 000 рёбер)</summary>
    public static string ModelWireTip => Get(nameof(ModelWireTip));

    /// <summary>Изнанка розовым: вывернутые грани и внутренняя сторона открытых мест</summary>
    public static string ModelBackTip => Get(nameof(ModelBackTip));

    /// <summary>Поднять тени: что есть в тёмном</summary>
    public static string HelperShadowsTip => Get(nameof(HelperShadowsTip));

    /// <summary>Приглушить света: что есть в ярком</summary>
    public static string HelperHighlightsTip => Get(nameof(HelperHighlightsTip));

    /// <summary>Пересвет {0:0.0} %, недосвет {1:0.0} %</summary>
    public static string HelperHistNote => Get(nameof(HelperHistNote));

    /// <summary>Точка фокуса камеры: розовая - в фокусе (Canon)</summary>
    public static string HelperAfTip => Get(nameof(HelperAfTip));

    /// <summary>Резкость {0} из 100 - по самым чётким краям в середине кадра; отдельные точки считаются за долю грани</summary>
    public static string HelperSharpScoreTip => Get(nameof(HelperSharpScoreTip));

    /// <summary>Версия</summary>
    public static string PreviewExeVersion => Get(nameof(PreviewExeVersion));

    /// <summary>Продукт</summary>
    public static string PreviewExeProduct => Get(nameof(PreviewExeProduct));

    /// <summary>Издатель</summary>
    public static string PreviewExeCompany => Get(nameof(PreviewExeCompany));

    /// <summary>Права</summary>
    public static string PreviewExeCopyright => Get(nameof(PreviewExeCopyright));

    /// <summary>Платформа</summary>
    public static string PreviewExePlatform => Get(nameof(PreviewExePlatform));

    /// <summary>Подпись</summary>
    public static string PreviewExeSignature => Get(nameof(PreviewExeSignature));

    /// <summary>программа с окнами</summary>
    public static string PreviewExeWindowsApp => Get(nameof(PreviewExeWindowsApp));

    /// <summary>консольная программа</summary>
    public static string PreviewExeConsoleApp => Get(nameof(PreviewExeConsoleApp));

    /// <summary>драйвер или системный модуль</summary>
    public static string PreviewExeNative => Get(nameof(PreviewExeNative));

    /// <summary>модуль EFI</summary>
    public static string PreviewExeEfi => Get(nameof(PreviewExeEfi));

    /// <summary>библиотека</summary>
    public static string PreviewExeLibrary => Get(nameof(PreviewExeLibrary));

    /// <summary>{0} — подпись действительна</summary>
    public static string PreviewExeSignedBy => Get(nameof(PreviewExeSignedBy));

    /// <summary>подпись действительна</summary>
    public static string PreviewExeSigned => Get(nameof(PreviewExeSigned));

    /// <summary>подпись не подтверждается — файл изменён после подписи или сертификату нет доверия</summary>
    public static string PreviewExeSignatureInvalid => Get(nameof(PreviewExeSignatureInvalid));

    /// <summary>нет встроенной подписи</summary>
    public static string PreviewExeUnsigned => Get(nameof(PreviewExeUnsigned));

    /// <summary>проверяется…</summary>
    public static string PreviewExeSignatureChecking => Get(nameof(PreviewExeSignatureChecking));

    /// <summary>не проверялась ({0})</summary>
    public static string PreviewExeSignatureNotChecked => Get(nameof(PreviewExeSignatureNotChecked));

    /// <summary>Проверить</summary>
    public static string PreviewExeCheckSignature => Get(nameof(PreviewExeCheckSignature));

    /// <summary>Проверка подписи читает файл целиком — у большого это десятки секунд, и начатую не прервать</summary>
    public static string PreviewExeCheckSignatureHint => Get(nameof(PreviewExeCheckSignatureHint));

    /// <summary>Только текст — форматирование не разобрано</summary>
    public static string PreviewDocumentTextNote => Get(nameof(PreviewDocumentTextNote));

    /// <summary>{0} из {1}</summary>
    public static string PreviewFindCount => Get(nameof(PreviewFindCount));

    /// <summary>Не найдено</summary>
    public static string PreviewFindNone => Get(nameof(PreviewFindNone));

    /// <summary>Ещё {0} дальше в файле — откройте его, чтобы увидеть</summary>
    public static string PreviewFindBeyond => Get(nameof(PreviewFindBeyond));

    /// <summary>Предыдущее (Shift+Enter)</summary>
    public static string PreviewFindPrevious => Get(nameof(PreviewFindPrevious));

    /// <summary>Следующее (Enter)</summary>
    public static string PreviewFindNext => Get(nameof(PreviewFindNext));

    /// <summary>Закрыть (Esc)</summary>
    public static string PreviewFindClose => Get(nameof(PreviewFindClose));

    /// <summary>Найти в тексте</summary>
    public static string PreviewFindBox => Get(nameof(PreviewFindBox));

    /// <summary>Сравнить — {0}</summary>
    public static string CompareTitle => Get(nameof(CompareTitle));

    /// <summary>Наложить: обе картинки на одном месте, Пробел переключает</summary>
    public static string CompareOverlay => Get(nameof(CompareOverlay));

    /// <summary>Показать другую (Пробел)</summary>
    public static string CompareSwitch => Get(nameof(CompareSwitch));

    /// <summary>Сравнить: у текстов — различия, остальное — рядом</summary>
    public static string CompareOpen => Get(nameof(CompareOpen));

    /// <summary>Сравнить — {0} ↔ {1}</summary>
    public static string CompareTitlePair => Get(nameof(CompareTitlePair));

    /// <summary>A: {0}</summary>
    public static string CompareSideA => Get(nameof(CompareSideA));

    /// <summary>B: {0}</summary>
    public static string CompareSideB => Get(nameof(CompareSideB));

    /// <summary>Различия одной колонкой; отжать — файлы рядом</summary>
    public static string CompareDiff => Get(nameof(CompareDiff));

    /// <summary>Файлы одинаковы</summary>
    public static string CompareIdentical => Get(nameof(CompareIdentical));

    /// <summary>Различаются только концы строк (CRLF и LF)</summary>
    public static string CompareLineEndings => Get(nameof(CompareLineEndings));

    /// <summary>git не найден — различия не подсвечены</summary>
    public static string CompareNoGit => Get(nameof(CompareNoGit));

    /// <summary>Файл больше 64 МБ — различия не считаются</summary>
    public static string CompareTooLarge => Get(nameof(CompareTooLarge));

    /// <summary>Различия посчитать не удалось</summary>
    public static string CompareFailed => Get(nameof(CompareFailed));

    /// <summary>Показано начало различий</summary>
    public static string CompareCut => Get(nameof(CompareCut));

    /// <summary>{0:N0} регион|{0:N0} региона|{0:N0} регионов</summary>
    public static string MenuCaptionSfzRegions => Get(nameof(MenuCaptionSfzRegions));

    /// <summary>{0:N0} сэмпл|{0:N0} сэмпла|{0:N0} сэмплов</summary>
    public static string MenuCaptionSfzSamples => Get(nameof(MenuCaptionSfzSamples));

    /// <summary>{0:N0} слой по силе|{0:N0} слоя по силе|{0:N0} слоёв по силе</summary>
    public static string MenuCaptionSfzLayers => Get(nameof(MenuCaptionSfzLayers));

    /// <summary>{0:N0} часть|{0:N0} части|{0:N0} частей</summary>
    public static string MenuCaptionSfzParts => Get(nameof(MenuCaptionSfzParts));

    /// <summary>нет {0:N0} файла|нет {0:N0} файлов|нет {0:N0} файлов</summary>
    public static string MenuCaptionSfzMissing => Get(nameof(MenuCaptionSfzMissing));

    /// <summary>Нет файла: {0}</summary>
    public static string PreviewSfzMissingFile => Get(nameof(PreviewSfzMissingFile));

    /// <summary>Переключатели</summary>
    public static string PreviewSfzSwitches => Get(nameof(PreviewSfzSwitches));

    /// <summary>Щёлкните клавишу</summary>
    public static string PreviewSfzPrompt => Get(nameof(PreviewSfzPrompt));

    /// <summary>сила {0}</summary>
    public static string PreviewSfzVelocity => Get(nameof(PreviewSfzVelocity));

    /// <summary>свой тон</summary>
    public static string PreviewSfzOwnPitch => Get(nameof(PreviewSfzOwnPitch));

    /// <summary>транспонирование {0}</summary>
    public static string PreviewSfzTranspose => Get(nameof(PreviewSfzTranspose));

    /// <summary>на этой ноте сэмпла нет</summary>
    public static string PreviewSfzNoSample => Get(nameof(PreviewSfzNoSample));

    /// <summary>переключатель {0}</summary>
    public static string PreviewSfzSwitch => Get(nameof(PreviewSfzSwitch));

    /// <summary>{0} — файла нет</summary>
    public static string PreviewSfzFileMissing => Get(nameof(PreviewSfzFileMissing));

    /// <summary>Текст инструмента вместо клавиш</summary>
    public static string PreviewSfzSourceHint => Get(nameof(PreviewSfzSourceHint));
}
