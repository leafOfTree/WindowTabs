namespace Bemo
open System.Globalization

/// One piece of user-visible text in every supported language. Every field is required, so a
/// missing translation is a compile error. All instances live in Strings.
type LocalizedText =
    { en:string; zh:string; ja:string; ar:string; ko:string; zhHant:string; es:string; fr:string; de:string; pt:string
      it:string; ru:string; hi:string; id:string; vi:string; tr:string; pl:string; nl:string; th:string; uk:string }

/// All user-visible text is compiled into the single WindowTabs.exe. (Satellite resource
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
    let literal value =
        { en=value; zh=value; ja=value; ar=value; ko=value; zhHant=value; es=value; fr=value; de=value; pt=value
          it=value; ru=value; hi=value; id=value; vi=value; tr=value; pl=value; nl=value; th=value; uk=value }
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
    let plain (text:LocalizedText) =
        match current() with
        | "zh" -> text.zh
        | "ja" -> text.ja
        | "ar" -> text.ar
        | "ko" -> text.ko
        | "zh-Hant" -> text.zhHant
        | "es" -> text.es
        | "fr" -> text.fr
        | "de" -> text.de
        | "pt-BR" -> text.pt
        | "it" -> text.it
        | "ru" -> text.ru
        | "hi" -> text.hi
        | "id" -> text.id
        | "vi" -> text.vi
        | "tr" -> text.tr
        | "pl" -> text.pl
        | "nl" -> text.nl
        | "th" -> text.th
        | "uk" -> text.uk
        | _ -> text.en
    /// GDI and the standard controls read text left to right unless told otherwise, which puts the
    /// words of an Arabic sentence around a Latin word, and its final full stop, in the wrong order.
    /// A right-to-left embedding keeps each text in reading order without mirroring the layout.
    let tr (text:LocalizedText) =
        let value = plain text
        if current()="ar" && value<>"" then "\u202B"+value+"\u202C" else value
    /// Every translation of a text, for search.
    let all (text:LocalizedText) =
        [text.en; text.zh; text.zhHant; text.ja; text.ar; text.ko; text.id; text.de; text.es; text.fr
         text.it; text.nl; text.pl; text.pt; text.vi; text.tr; text.ru; text.uk; text.hi; text.th]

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
