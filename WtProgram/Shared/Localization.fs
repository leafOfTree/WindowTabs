namespace Bemo
open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.Globalization
open System.IO
open System.Text

/// All 20 supported translations in a record, used for inline dynamic/formatted entries and release notes.
type LocalizedRecord =
    { en:string; zh:string; ja:string; ar:string; ko:string; zhHant:string; es:string; fr:string; de:string; pt:string
      it:string; ru:string; hi:string; id:string; vi:string; tr:string; pl:string; nl:string; th:string; uk:string }
    static member empty =
        { en=""; zh=""; ja=""; ar=""; ko=""; zhHant=""; es=""; fr=""; de=""; pt=""
          it=""; ru=""; hi=""; id=""; vi=""; tr=""; pl=""; nl=""; th=""; uk="" }

module internal LocaleStore =
    let allCodes =
        [| "en"; "zh"; "zh-Hant"; "ja"; "ar"; "ko"; "id"; "de"; "es"; "fr"
           "it"; "nl"; "pl"; "pt-BR"; "vi"; "tr"; "ru"; "uk"; "hi"; "th" |]

    let private unescape (s:string) =
        if s.IndexOf('\\') < 0 then s
        else
            let sb = StringBuilder(s.Length)
            let mutable i = 0
            while i < s.Length do
                if s.[i] = '\\' && i + 1 < s.Length then
                    match s.[i + 1] with
                    | '\\' -> sb.Append('\\') |> ignore; i <- i + 2
                    | 'n' -> sb.Append('\n') |> ignore; i <- i + 2
                    | 't' -> sb.Append('\t') |> ignore; i <- i + 2
                    | 'r' -> sb.Append('\r') |> ignore; i <- i + 2
                    | c -> sb.Append('\\').Append(c) |> ignore; i <- i + 2
                else
                    sb.Append(s.[i]) |> ignore
                    i <- i + 1
            sb.ToString()

    let private loadGate = obj()
    let private keyIndex = Dictionary<string, int>(1400, StringComparer.Ordinal)
    let private tables = ConcurrentDictionary<string, string[]>(StringComparer.Ordinal)

    let private readEntryFromArchive (archive:obj) (code:string) =
#if !RELEASE_NOTES
        let archive = archive :?> System.IO.Compression.ZipArchive
        let entry = archive.GetEntry(code + ".tsv")
        if isNull entry then failwithf "Missing locale '%s.tsv' in Locale.zip" code
        use reader = new StreamReader(entry.Open(), Encoding.UTF8)
        let values = ResizeArray<string>(max 1400 keyIndex.Count)
        for _ in 1..keyIndex.Count do values.Add(null)
        while not reader.EndOfStream do
            let line = reader.ReadLine()
            if not (String.IsNullOrEmpty(line)) then
                let tab = line.IndexOf('\t')
                if tab > 0 then
                    let key = line.Substring(0, tab)
                    let value = unescape (line.Substring(tab + 1))
                    let idx =
                        match keyIndex.TryGetValue(key) with
                        | true, i -> i
                        | false, _ ->
                            let i = keyIndex.Count
                            keyIndex.[key] <- i
                            i
                    while values.Count <= idx do values.Add(null)
                    values.[idx] <- value
        tables.[code] <- values.ToArray()
#else
        ignore archive
        tables.[code] <- [||]
#endif

    let private ensureLoaded (code:string) =
        match tables.TryGetValue(code) with
        | true, arr -> arr
        | false, _ ->
            lock loadGate (fun () ->
                match tables.TryGetValue(code) with
                | true, arr -> arr
                | false, _ ->
#if !RELEASE_NOTES
                    use stream = typeof<LocalizedRecord>.Assembly.GetManifestResourceStream("Locale.zip")
                    if isNull stream then failwith "Embedded Locale.zip resource is missing"
                    use archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read)
                    readEntryFromArchive archive code
#else
                    readEntryFromArchive null code
#endif
                    tables.[code])

    let ensureAllLoaded () =
        if tables.Count < allCodes.Length then
            lock loadGate (fun () ->
                if tables.Count < allCodes.Length then
#if !RELEASE_NOTES
                    use stream = typeof<LocalizedRecord>.Assembly.GetManifestResourceStream("Locale.zip")
                    if isNull stream then failwith "Embedded Locale.zip resource is missing"
                    use archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read)
                    for code in allCodes do
                        if not (tables.ContainsKey(code)) then
                            readEntryFromArchive archive code
#else
                    for code in allCodes do
                        if not (tables.ContainsKey(code)) then
                            readEntryFromArchive null code
#endif
            )

    let lookup (code:string) (key:string) =
        let arr = ensureLoaded code
        let found, idx = lock loadGate (fun () -> keyIndex.TryGetValue(key))
        if found && idx < arr.Length && not (isNull arr.[idx]) then arr.[idx]
        elif code <> "en" then
            let enArr = ensureLoaded "en"
            let enFound, enIdx = lock loadGate (fun () -> keyIndex.TryGetValue(key))
            if enFound && enIdx < enArr.Length && not (isNull enArr.[enIdx]) then enArr.[enIdx]
            else failwithf "Missing translation key '%s' for language '%s'" key code
        else failwithf "Missing translation key '%s' for language '%s'" key code

    let loadedLanguages () = tables.Keys |> Seq.toList

/// One piece of user-visible text in every supported language. Static entries live in
/// Resources/Locale/*.tsv (packed into Locale.zip); formatted entries use LocalizedRecord inline.
[<CustomEquality; NoComparison>]
type LocalizedText =
    | Key of string
    | Literal of string
    | Inline of LocalizedRecord
    | Dynamic of (string -> string)
    member this.forLanguage(code:string) =
        match this with
        | Literal value -> value
        | Key key -> LocaleStore.lookup code key
        | Dynamic f -> f code
        | Inline r ->
            match code with
            | "zh" -> r.zh | "zh-Hant" -> r.zhHant | "ja" -> r.ja | "ar" -> r.ar | "ko" -> r.ko
            | "id" -> r.id | "de" -> r.de | "es" -> r.es | "fr" -> r.fr | "it" -> r.it
            | "nl" -> r.nl | "pl" -> r.pl | "pt-BR" -> r.pt | "vi" -> r.vi | "tr" -> r.tr
            | "ru" -> r.ru | "uk" -> r.uk | "hi" -> r.hi | "th" -> r.th | _ -> r.en
    member this.en = this.forLanguage "en"
    member this.zh = this.forLanguage "zh"
    member this.zhHant = this.forLanguage "zh-Hant"
    member this.ja = this.forLanguage "ja"
    member this.ar = this.forLanguage "ar"
    member this.ko = this.forLanguage "ko"
    member this.id = this.forLanguage "id"
    member this.de = this.forLanguage "de"
    member this.es = this.forLanguage "es"
    member this.fr = this.forLanguage "fr"
    member this.it = this.forLanguage "it"
    member this.nl = this.forLanguage "nl"
    member this.pl = this.forLanguage "pl"
    member this.pt = this.forLanguage "pt-BR"
    member this.vi = this.forLanguage "vi"
    member this.tr = this.forLanguage "tr"
    member this.ru = this.forLanguage "ru"
    member this.uk = this.forLanguage "uk"
    member this.hi = this.forLanguage "hi"
    member this.th = this.forLanguage "th"
    static member key k = Key k
    static member ofRecord r = Inline r
    static member dynamic f = Dynamic f
    static member empty = Literal ""
    override this.Equals(other) =
        match other with
        | :? LocalizedText as that ->
            match this, that with
            | Key a, Key b when a = b -> true
            | Literal a, Literal b -> a = b
            | _ ->
                this.en = that.en &&
                (LocaleStore.allCodes |> Array.forall (fun code -> this.forLanguage code = that.forLanguage code))
        | _ -> false
    override this.GetHashCode() = StringComparer.Ordinal.GetHashCode(this.en)

/// All user-visible text is packed into the single WindowTabs.exe. (Satellite resource
/// assemblies cannot be statically linked, so a .resx translation would not ship.)
module Localization =
    /// Supported languages: code, name shown in the language menu, compact label.
    let languages =
        [| "en","English","EN"
           "zh","简体中文","简"
           "zh-Hant","繁體中文","繁"
           "ja","日本語","日"
           "ar","العربية","ع"
           "ko","한국어","한"
           "id","Bahasa Indonesia","ID"
           "de","Deutsch","DE"
           "es","Español","ES"
           "fr","Français","FR"
           "it","Italiano","IT"
           "nl","Nederlands","NL"
           "pl","Polski","PL"
           "pt-BR","Português (Brasil)","PT"
           "vi","Tiếng Việt","VI"
           "tr","Türkçe","TR"
           "ru","Русский","РУ"
           "uk","Українська","УК"
           "hi","हिन्दी","हिन्दी"
           "th","ไทย","ไทย" |]
    /// Uses the same string in every language: for invariant labels such as native language names,
    /// and as a temporary English fallback in Strings.fs during development (rejected by check_translations.py).
    let literal value = Literal value
    /// Values of the language setting: "system" follows the Windows display language.
    let preferences = "system" :: [for code,_,_ in languages -> code]
    let mutable private preference = "system"
    let setPreference (value:string) = preference <- value
    /// The language text is shown in; any unsupported language falls back to English.
    let current() =
        let code =
            if preference <> "system" then preference
            else
                let culture = CultureInfo.CurrentUICulture
                match culture.TwoLetterISOLanguageName with
                | "zh" ->
                    let tags = culture.Name.ToLowerInvariant().Split('-')
                    if Array.contains "hans" tags then "zh"
                    elif tags |> Array.exists (function "hant" | "tw" | "hk" | "mo" | "cht" -> true | _ -> false) then "zh-Hant"
                    else "zh"
                | "pt" -> "pt-BR"
                | language -> language
        if languages |> Array.exists (fun (c,_,_) -> c=code) then code else "en"
    /// The text in the current language as written, for values that are parsed or saved.
    let plain (text:LocalizedText) = text.forLanguage (current())
    /// GDI and the standard controls read text left to right unless told otherwise, which puts the
    /// words of an Arabic sentence around a Latin word, and its final full stop, in the wrong order.
    /// A right-to-left embedding keeps each text in reading order without mirroring the layout.
    let tr (text:LocalizedText) =
        let value = plain text
        if current()="ar" && value<>"" then "\u202B"+value+"\u202C" else value
    /// Every translation of a text, for search.
    let all (text:LocalizedText) =
        match text with
        | Key _ | Dynamic _ -> LocaleStore.ensureAllLoaded ()
        | Literal _ | Inline _ -> ()
        [ for code,_,_ in languages -> text.forLanguage code ]
    /// Languages whose translation table has been loaded from Locale.zip.
    let loadedLanguages () = LocaleStore.loadedLanguages ()

/// Search every language regardless of the Windows locale. Keep the original text for display.
module SearchText =
    let private variants = [|'I';'İ';'ı';'\u0307';'\u0640';'\u064b';'\u064c';'\u064d';'\u064e';'\u064f';'\u0650';'\u0651';'\u0652';'\u0670'|]
    // Only Arabic elongation and optional vowel marks, plus the dot in decomposed Turkish İ.
    // Other scripts, including Hindi and Thai, need their combining marks to distinguish words.
    let private optional (text:string) i =
        match text.[i] with
        | '\u0307' -> i>0 && (text.[i-1]='i' || text.[i-1]='I')
        | '\u0640' | '\u0670' -> true
        | c -> c>='\u064b' && c<='\u0652'
    let fold (text:string) =
        if text.IndexOfAny(variants)<0 then text
        else
            let result = System.Text.StringBuilder(text.Length)
            for i in 0..text.Length-1 do
                if not (optional text i) then
                    let c = match text.[i] with 'I' | 'İ' | 'ı' -> 'i' | c -> c
                    result.Append(c) |> ignore
            if result.Length=0 then text else result.ToString()
    let key text = (fold text).ToLowerInvariant()
    /// Include a letter's marks in its highlight and keep later matches at their true offsets.
    let originalRange (text:string) (start,length) =
        let mutable first,stop = start,start+length
        let mutable i = 0
        while i<text.Length && i<=stop do
            if optional text i then
                if i<=first then first <- first+1
                stop <- stop+1
            i <- i+1
        if stop>text.Length then start,length else first,stop-first

[<AutoOpen>]
module LocalizationOperators =
    /// The text in the current language.
    let tr text = Localization.tr text
