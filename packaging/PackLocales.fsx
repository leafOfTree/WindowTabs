// Keep translators' TSVs independent of the row order used by the embedded tables.
#load "../WtProgram/Shared/Localization.fs"

open System
open System.Collections.Generic
open System.IO
open System.IO.Compression
open System.Text

let source, output = fsi.CommandLineArgs.[1], fsi.CommandLineArgs.[2]
let utf8 = UTF8Encoding(false, true)

let read code =
    let path = Path.Combine(source,code+".tsv")
    let values = Dictionary<string,string>(StringComparer.Ordinal)
    for line in File.ReadLines(path,utf8) do
        if line <> "" then
            let tab = line.IndexOf('\t')
            if tab <= 0 then failwithf "Expected a key and a value in %s" path
            let key = line.Substring(0,tab)
            if not (values.TryAdd(key,line.Substring(tab+1))) then
                failwithf "Duplicate key %s in %s" key path
    values

let pack (stream:Stream) =
    use archive = new ZipArchive(stream,ZipArchiveMode.Create,true)
    let write name (lines:seq<string>) =
        let entry = archive.CreateEntry(name,CompressionLevel.SmallestSize)
        entry.LastWriteTime <- DateTimeOffset(1980,1,1,0,0,0,TimeSpan.Zero)
        use writer = new StreamWriter(entry.Open(),utf8)
        writer.NewLine <- "\n"
        for line in lines do writer.WriteLine(line)

    let english = read "en"
    let keys = english.Keys |> Seq.toArray
    write "keys" keys
    for code,_,_ in Bemo.Localization.languages do
        let values = if code="en" then english else read code
        for key in values.Keys do
            if not (english.ContainsKey key) then failwithf "Unknown key %s in %s.tsv" key code
        // An absent translation falls back to English. An explicit empty value stays empty.
        write (code+".tsv") (keys |> Seq.map(fun key -> values.GetValueOrDefault(key,english.[key])))

let buffer = new MemoryStream()
pack buffer
File.WriteAllBytes(output,buffer.ToArray())
