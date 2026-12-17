namespace Bemo
open System.Drawing

/// Like the color picker, the editor is built with the settings controls later in compile order.
module BorderEditor =
    let mutable show : WindowGroup -> Rectangle -> unit = fun _ _ -> ()
    let mutable showGlobal : ISettings -> Rectangle -> unit = fun _ _ -> ()
