namespace Bemo

open System
open System.IO.Compression

/// Unicode 17 emoji-test order and CLDR annotations, packed by packaging/import_emoji_annotations.py.
module EmojiCatalog =
    type Entry = { emoji:string; name:string; names:string; keywords:string }

    let private read file =
        use stream = typeof<Entry>.Assembly.GetManifestResourceStream("EmojiAnnotations.zip")
        use archive = new ZipArchive(stream,ZipArchiveMode.Read)
        use reader = new IO.StreamReader(archive.GetEntry(file).Open())
        [| while not reader.EndOfStream do yield reader.ReadLine().Split('\t') |]

    // Font support depends on the emoji, not the language. Opening the common page only needs
    // the names, so defer the font scan until the first search or category change.
    let private catalog = lazy (read "catalog.tsv")
    let private supported = lazy (Bemo.Win32.Forms.EmojiBitmap.Supported(catalog.Value |> Array.map(fun row -> row.[0])))
    type Catalog internal (code:string) =
        let entries = lazy (
            let local = if code="en" || code="zh" then None else Some(read (code+".tsv"))
            catalog.Value |> Array.mapi(fun i row ->
                let name,extra =
                    match local with
                    | Some table -> table.[i].[0],table.[i].[1]
                    | None -> row.[1].Split('|').[if code="zh" then 0 else 1],""
                { emoji=row.[0]; name=name
                  names=SearchText.key (row.[1]+"|"+name)
                  keywords=if extra="" then row.[2] else row.[2]+" "+SearchText.fold extra }))
        let labels = lazy (Threading.Tasks.Task.Run<Collections.Generic.IDictionary<string,string>>(fun () ->
            entries.Value |> Seq.map(fun row -> row.emoji,row.name) |> dict))
        let visible = lazy (Threading.Tasks.Task.Run<Entry[]>(fun () ->
            let mask = supported.Value
            entries.Value |> Array.mapi(fun i row -> if mask.[i] then Some row else None) |> Array.choose id))
        member _.names = labels
        member _.available = visible

    /// Each picker keeps the language it opened in. Do not retain a full index for every language
    /// the user has tried.
    let private gate = obj()
    let mutable private cached : (string * Catalog) option = None
    let current() =
        let code = Localization.current()
        lock gate (fun () ->
            match cached with
            | Some(language,entries) when language=code -> entries
            | _ ->
                let entries = Catalog code
                cached <- Some(code,entries)
                entries)

    let displayName (index:Collections.Generic.IDictionary<string,string>) (emoji:string) =
        match index.TryGetValue emoji with
        | true,name -> name
        | _ -> emoji

    let private tones = [|"";"🏻";"🏼";"🏽";"🏾";"🏿"|]

    /// Keep each category to one page. Search covers the full supported catalog.
    let private picks = lazy (
        [|
            "😀 😃 😄 😁 😆 😅 😂 🤣 😊 😇 🙂 😉 😌 😍 🥰 😘 😋 😜 🤪 🤗 🤭 🤔 🤫 🫡 😎 🤓 🥳 🤩 😏 🙃 😐 🙄 😬 😮 😴 🥱 😭 😢 🥺 😤 😡 🤯 😱 😳 🥶 🥵 🤒 🤢 🤕 🥴 🤡 👻 💀 👽 🤖 😺 😻 🙈 🙉 🙊 ❤️ 🧡 💛 💚 💙 💜 🖤 🤍 💔 💕 💯 💥 💫 💦 💨 💬 💭 💤 🔥 ⭐"
            "👍 👎 👌 ✌️ 🤞 🤟 🤘 🤙 👋 🤚 ✋ 👏 🙌 🫶 🙏 🤝 💪 👊 ✊ 🤛 👈 👉 👆 👇 ☝️ ✍️ 🤳 👀 🙋 🤷 🤦 🙇 💁 🙅 🙆 🤹 👶 🧒 👦 👧 🧑 👨 👩 👴 👵 💃 🕺 🏃 🚶 🧘 🚴 🧑‍💻 🧑‍🎨 🧑‍🔬 🧑‍🚀 🧑‍🎓 🧑‍🏫 🧑‍🍳 👮 🕵️ 🥷 🦸 🧙 🧚 🎅 🏊 🏄 🧗 🏋️ 🤸 🤾 🤺 🏌️ 🏇 🚣 👤 👥"
            "🐶 🐱 🐭 🐹 🐰 🦊 🐻 🐼 🐨 🐯 🦁 🐮 🐷 🐸 🐵 🐔 🐧 🐦 🐤 🦆 🦉 🦅 🦄 🐴 🐝 🦋 🐌 🐞 🐜 🕷️ 🐢 🐍 🦖 🐙 🐠 🐬 🐳 🦈 🦀 🦭 🐘 🦒 🦌 🐿️ 🦔 🦥 🐾 🐉 🦜 🦩 🌵 🎄 🌲 🌳 🌴 🌱 🌿 ☘️ 🍀 🍁 🍂 🍃 🌷 🌹 🌸 🌻 🌼 🍄 🪴 🪷"
            "🍏 🍎 🍐 🍊 🍋 🍌 🍉 🍇 🍓 🫐 🍒 🍑 🥭 🍍 🥝 🥥 🥑 🍅 🥕 🌽 🌶️ 🥦 🍞 🥐 🥨 🧀 🍳 🥓 🍗 🍔 🍟 🍕 🌭 🌮 🥪 🍜 🍝 🍣 🍱 🍙 🍦 🍩 🍪 🎂 🍰 🍫 🍬 🍿 🍯 🥛 ☕ 🍵 🧋 🥤 🍺 🍷 🥂 🍹 🍽️ 🥢"
            "🚗 🚕 🚌 🚓 🚑 🚒 🚚 🏎️ 🛵 🚲 🚂 🚆 🚇 ✈️ 🚁 🚀 🛸 🛰️ 🚢 ⛵ ⚓ 🚦 🚧 ⛽ 🗺️ 🧭 🌍 🌎 🌏 🌐 🏠 🏢 🏫 🏥 🏦 🏰 🗼 🗽 ⛺ 🏝️ 🏔️ 🌋 🏖️ 🌅 🌃 🌉 🌙 🌕 ☀️ 🌈 ☁️ ⛈️ ❄️ 💧 🌊 ⏰ ⏳ ⌚"
            "🎉 🎁 🎈 🎯 🏆 🥇 ⚽ 🏀 🎾 🎮 🎲 🧩 ♟️ 🎨 🧵 🎭 🎬 🎤 🎧 🎵 🎸 🎹 📷 📹 📺 📻 📱 💻 🖥️ ⌨️ 🖱️ 🖨️ 💾 💿 🔋 🔌 💡 🔦 🔍 📚 📖 📓 📝 ✏️ 🖊️ 📄 📰 📂 📁 🗂️ 📅 📆 📋 📌 📍 📎 ✂️ 📏 📊 📈 📉 💼 📦 ✉️ 📧 📬 📞 📢 🔔 🔕 🔒 🔓 🔑 🛡️ 🔧 🔨 🛠️ ⚙️ 🧰 🧲 🔬 🔭 🧪 🧬 💊 🩺 🛒 💰 💳 💎 👑 🎓 👓 🕶️ 👕 🎒 🧹 🗑️ 🔗 🔖"
            "✅ ❌ ⚠️ ⛔ 🚫 ❓ ❗ ✔️ ☑️ ➕ ➖ ✖️ ➗ ♾️ 🔁 🔄 🔀 ▶️ ⏸️ ⏹️ ⏺️ ⏩ ⏪ ⬆️ ⬇️ ⬅️ ➡️ ↗️ ↩️ 🔴 🟠 🟡 🟢 🔵 🟣 ⚫ ⚪ 🟤 🔘 🟥 🟧 🟨 🟩 🟦 🟪 ⬛ ⬜ 🔶 🔷 🔺 🔻 ♻️ ⚡ ℹ️ 🆕 🆗 🆙 🚩 🏁"
        |] |> Array.map(fun line -> line.Split(' ')))

    let private withTone (supported:Collections.Generic.HashSet<string>) tone (emoji:string) =
        if tone=0 then emoji
        else
            let parts = emoji.Split('\u200d')
            parts.[0] <- parts.[0].Replace("\ufe0f","") + tones.[tone]
            let variant = String.Join("\u200d",parts)
            if supported.Contains variant then variant else emoji

    /// Compare whole labels without splitting every matching row into strings.
    let private exactName (names:string) (key:string) =
        let rec check first =
            let separator = names.IndexOf('|',first)
            let last = if separator<0 then names.Length else separator
            (last-first=key.Length && String.CompareOrdinal(names,first,key,0,key.Length)=0) ||
            (separator>=0 && check (separator+1))
        check 0

    let find (rows:Entry[]) category (query:string) tone =
        let key = SearchText.key (query.Trim())
        if key="" then
            if category=0 then EmojiChoice.favorites
            else
                let supported = Collections.Generic.HashSet<string>(rows |> Seq.map(fun row -> row.emoji))
                let page = picks.Value.[category-1] |> Array.filter supported.Contains
                if category=2 then page |> Array.map (withTone supported tone) else page
        else
            let words = key.Split([|' '|],StringSplitOptions.RemoveEmptyEntries)
            let exact,other = ResizeArray<string>(),ResizeArray<string>()
            for row in rows do
                if row.emoji=key then exact.Add row.emoji
                else
                    let mutable i = 0
                    while i<words.Length && (row.names.Contains(words.[i]) || row.keywords.Contains(words.[i])) do
                        i <- i+1
                    if i=words.Length then
                        if exactName row.names key then exact.Add row.emoji
                        else other.Add row.emoji
            let matches = Array.zeroCreate (exact.Count+other.Count)
            exact.CopyTo(matches,0)
            other.CopyTo(matches,exact.Count)
            matches
