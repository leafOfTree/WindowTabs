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
/// Keep the generated PR list behind a disclosure, leaving contributors and the comparison link visible.
let collapseChanges (notes:string) =
    let heading = "## What's Changed"
    let lines = notes.Replace("\r\n","\n").Split('\n')
    match Array.tryFindIndex ((=) heading) lines with
    | None -> notes
    | Some start ->
        let rest = Array.skip (start+1) lines
        let isFooter (line:string) = line.StartsWith("## ") || line.StartsWith("**Full Changelog**")
        let stop = Array.tryFindIndex isFooter rest |> Option.defaultValue rest.Length
        let items,footer = Array.splitAt stop rest
        let list = (String.concat "\n" items).Trim()
        if list="" then notes else
        [String.concat "\n" lines.[0..start-1]
         "<details>\n<summary>What's Changed</summary>\n\n"+list+"\n\n</details>"
         String.concat "\n" footer]
        |> List.map (fun text -> text.Trim())
        |> List.filter ((<>) "")
        |> String.concat "\n\n"

let changes = File.ReadAllText(fsi.CommandLineArgs.[1]).Trim() |> collapseChanges
let body = String.concat "\n\n" ([highlights "en"; changes] @ blocks)
if body.Length>125000 then failwithf "Release body exceeds GitHub's limit (%d characters)" body.Length
File.WriteAllText(fsi.CommandLineArgs.[2],body)
