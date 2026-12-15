#load "../WtProgram/Shared/Localization.fs"
#load "../WtProgram/Shared/Strings.fs"

open System
open System.IO
open Bemo

let highlights code =
    Localization.setPreference code
    let text = (Localization.plain Strings.releaseSummary).Trim()
    if text="" || text.Contains("--") then failwithf "Empty or unsafe release summary for %s" code
    text

let blocks =
    [for code,_,_ in Localization.languages ->
        sprintf "<!-- windowtabs:notes %s\n%s\n-->" code (highlights code)]
let changes = File.ReadAllText(fsi.CommandLineArgs.[1]).Trim()
let body = String.concat "\n\n" ([highlights "en"; changes] @ blocks)
if body.Length>125000 then failwithf "Release body exceeds GitHub's limit (%d characters)" body.Length
File.WriteAllText(fsi.CommandLineArgs.[2],body)
