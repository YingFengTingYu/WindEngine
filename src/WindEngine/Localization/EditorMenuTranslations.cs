namespace WindEngine;

internal static class EditorMenuTranslations
{
    internal static readonly string[] Keys = ["ui.edit.select_all", "ui.edit.cut", "ui.edit.copy", "ui.edit.paste"];
    private static readonly Dictionary<string, string[]> Translations = Parse();

    internal static IReadOnlyList<string> Cultures { get; } = Array.AsReadOnly(Translations.Keys.ToArray());

    internal static string Lookup(string culture, int index) =>
        Translations.TryGetValue(culture, out string[] values) ? values[index] : null;

    internal static string English(int index) => Translations["en"][index];

    private static Dictionary<string, string[]> Parse()
    {
        // Locale | Select all | Cut | Copy | Paste
        const string table = """
            af|Kies alles|Knip|Kopieer|Plak
            ar|تحديد الكل|قص|نسخ|لصق
            bg|Избиране на всичко|Изрязване|Копиране|Поставяне
            bn|সব নির্বাচন করুন|কাটুন|কপি করুন|পেস্ট করুন
            ca|Selecciona-ho tot|Retalla|Copia|Enganxa
            cs|Vybrat vše|Vyjmout|Kopírovat|Vložit
            cy|Dewis popeth|Torri|Copïo|Gludo
            da|Vælg alt|Klip|Kopiér|Sæt ind
            de|Alles auswählen|Ausschneiden|Kopieren|Einfügen
            el|Επιλογή όλων|Αποκοπή|Αντιγραφή|Επικόλληση
            en|Select all|Cut|Copy|Paste
            es|Seleccionar todo|Cortar|Copiar|Pegar
            et|Vali kõik|Lõika|Kopeeri|Kleebi
            eu|Hautatu dena|Ebaki|Kopiatu|Itsatsi
            fa|انتخاب همه|برش|کپی|چسباندن
            fi|Valitse kaikki|Leikkaa|Kopioi|Liitä
            fil|Piliin lahat|Gupitin|Kopyahin|I-paste
            fr|Tout sélectionner|Couper|Copier|Coller
            ga|Roghnaigh uile|Gearr|Cóipeáil|Greamaigh
            gl|Seleccionar todo|Cortar|Copiar|Pegar
            he|בחירת הכול|גזירה|העתקה|הדבקה
            hi|सभी चुनें|काटें|कॉपी करें|चिपकाएँ
            hr|Odaberi sve|Izreži|Kopiraj|Zalijepi
            hu|Az összes kijelölése|Kivágás|Másolás|Beillesztés
            id|Pilih semua|Potong|Salin|Tempel
            is|Velja allt|Klippa|Afrita|Líma
            it|Seleziona tutto|Taglia|Copia|Incolla
            ja|すべて選択|切り取り|コピー|貼り付け
            kk|Барлығын таңдау|Қиып алу|Көшіру|Қою
            ko|모두 선택|잘라내기|복사|붙여넣기
            lt|Pažymėti viską|Iškirpti|Kopijuoti|Įklijuoti
            lv|Atlasīt visu|Izgriezt|Kopēt|Ielīmēt
            mk|Избери сè|Исечи|Копирај|Залепи
            ms|Pilih semua|Potong|Salin|Tampal
            nb|Merk alt|Klipp ut|Kopier|Lim inn
            nl|Alles selecteren|Knippen|Kopiëren|Plakken
            nn|Merk alt|Klipp ut|Kopier|Lim inn
            no|Merk alt|Klipp ut|Kopier|Lim inn
            pl|Zaznacz wszystko|Wytnij|Kopiuj|Wklej
            pt|Selecionar tudo|Cortar|Copiar|Colar
            ro|Selectează tot|Decupează|Copiază|Lipește
            ru|Выбрать всё|Вырезать|Копировать|Вставить
            sk|Vybrať všetko|Vystrihnúť|Kopírovať|Prilepiť
            sl|Izberi vse|Izreži|Kopiraj|Prilepi
            sr|Изабери све|Исеци|Копирај|Налепи
            sr-latn|Izaberi sve|Iseci|Kopiraj|Nalepi
            sv|Markera allt|Klipp ut|Kopiera|Klistra in
            sw|Chagua zote|Kata|Nakili|Bandika
            ta|அனைத்தையும் தேர்ந்தெடு|வெட்டு|நகலெடு|ஒட்டு
            th|เลือกทั้งหมด|ตัด|คัดลอก|วาง
            tr|Tümünü seç|Kes|Kopyala|Yapıştır
            uk|Вибрати все|Вирізати|Копіювати|Вставити
            ur|سب منتخب کریں|کاٹیں|کاپی کریں|پیسٹ کریں
            vi|Chọn tất cả|Cắt|Sao chép|Dán
            zh-hans|全选|剪切|复制|粘贴
            zh-hant|全選|剪下|複製|貼上
            """;
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (string line in table.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Split('|');
            if (fields.Length != 5 || fields.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException($"Invalid editor menu translation: {line}");
            result.Add(fields[0], fields[1..]);
        }
        result.Add("zh", result["zh-hans"]);
        return result;
    }
}
