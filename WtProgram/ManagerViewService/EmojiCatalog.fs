namespace Bemo

open System

/// Unicode 17 emoji-test order with CLDR English and Chinese annotations.
/// The embedded file ends with a blank line and the Unicode data licence.
module EmojiCatalog =
    type Entry = { emoji:string; names:string; keywords:string }

    let private read() =
        use stream = typeof<Entry>.Assembly.GetManifestResourceStream("EmojiCatalog.txt")
        use reader = new IO.StreamReader(stream)
        let entries = ResizeArray<Entry>()
        let mutable line = reader.ReadLine()
        while not (String.IsNullOrEmpty line) do
            let fields = line.Split('\t')
            entries.Add({emoji=fields.[1];names=fields.[2];keywords=fields.[3]})
            line <- reader.ReadLine()
        entries.ToArray()

    // Tooltips need the annotations but should never trigger the font support scan.
    let private catalog = lazy (read())
    let names = lazy (Threading.Tasks.Task.Run<Collections.Generic.IDictionary<string,string[]>>(fun () ->
        catalog.Value |> Seq.map(fun row -> row.emoji,row.names.Split('|')) |> dict))

    let displayName (index:Collections.Generic.IDictionary<string,string[]>) (emoji:string) =
        match index.TryGetValue emoji with
        | true,labels when labels.Length>1 ->
            match Localization.current() with
            | "zh" | "zh-Hant" -> labels.[0]
            | _ -> labels.[1]
        | _ -> emoji

    let private supportedRows() =
        let rows = catalog.Value
        let supported = Bemo.Win32.Forms.EmojiBitmap.Supported(rows |> Array.map(fun row -> row.emoji))
        rows |> Array.mapi(fun i row -> if supported.[i] then Some row else None) |> Array.choose id

    let available = lazy (Threading.Tasks.Task.Run<Entry[]>(fun () -> supportedRows()))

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

    let find (rows:Entry[]) category (query:string) tone =
        let key = query.Trim().ToLowerInvariant()
        if key="" then
            if category=0 then EmojiChoice.favorites
            else
                let supported = Collections.Generic.HashSet<string>(rows |> Seq.map(fun row -> row.emoji))
                let page = picks.Value.[category-1] |> Array.filter supported.Contains
                if category=2 then page |> Array.map (withTone supported tone) else page
        else
            let words = key.Split([|' '|],StringSplitOptions.RemoveEmptyEntries)
            let exact,other =
                rows |> Array.filter(fun row ->
                    row.emoji=key || words |> Array.forall(fun word -> row.names.Contains(word) || row.keywords.Contains(word)))
                |> Array.partition(fun row -> row.emoji=key || row.names.Split('|') |> Array.contains key)
            Array.append exact other |> Array.map(fun row -> row.emoji)
