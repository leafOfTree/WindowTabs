namespace Bemo
open System
open System.Globalization
open System.Windows.Forms

[<RequireQualifiedAccess>]
type FocusPhase = Countdown | Work | Break

type FocusTime =
    { phase:FocusPhase
      seconds:int
      duration:int
      paused:bool }
    member this.Progress = 1.0 - float this.seconds / float this.duration
    member this.Text =
        let minutes = this.seconds/60
        let seconds = this.seconds%60
        if minutes<60 then sprintf "%02d:%02d" minutes seconds
        else sprintf "%d:%02d:%02d" (minutes/60) (minutes%60) seconds
    member this.Label =
        match this.phase with
        | FocusPhase.Countdown -> tr Strings.FocusTimer.timer
        | FocusPhase.Work -> tr Strings.FocusTimer.pomodoro
        | FocusPhase.Break -> tr Strings.FocusTimer.rest

type private TimerPosition = RunningUntil of int64 | PausedFor of int64

/// One clock per focus session. A bar can be rebuilt or hidden without resetting it.
type FocusTimer(?now:unit -> int64, ?notify:string -> string -> unit) =
    let clock = Diagnostics.Stopwatch.StartNew()
    let now = defaultArg now (fun () -> clock.ElapsedMilliseconds)
    let notify = defaultArg notify Notice.show
    let tick = new Timer()
    let changed = Event<FocusTime option>()
    let mutable position : (FocusPhase * int * TimerPosition) option = None
    let mutable reading : FocusTime option = None
    let minute = 60000L
    let show value =
        if value<>reading then
            reading <- value
            changed.Trigger value
    let refresh time =
        tick.Stop()
        let display phase duration paused remaining =
            // Keep the deadline precise while the progress bar and readout share a one-second reading.
            let seconds = int ((remaining+999L)/1000L)
            if not paused then
                tick.Interval <- max 1 (int ((remaining-1L)%1000L)+1)
                tick.Start()
            show (Some {phase=phase;seconds=seconds;duration=duration;paused=paused})
        match position with
        | None -> show None
        | Some(phase,duration,PausedFor remaining) -> display phase duration true remaining
        | Some(phase,duration,RunningUntil due) when due>time -> display phase duration false (due-time)
        | Some(FocusPhase.Work,_,RunningUntil due) when due+5L*minute>time ->
            // Keep the original deadline if Windows was busy at the transition.
            let finish = due+5L*minute
            position <- Some(FocusPhase.Break,5*60,RunningUntil finish)
            display FocusPhase.Break (5*60) false (finish-time)
            notify (tr Strings.FocusTimer.pomodoro) (tr Strings.FocusTimer.takeBreak)
        | Some(phase,_,_) ->
            position <- None
            show None
            let title = if phase=FocusPhase.Countdown then Strings.FocusTimer.timer else Strings.FocusTimer.pomodoro
            notify (tr title) (tr Strings.FocusTimer.finished)
    let start phase minutes =
        let time = now()
        position <- Some(phase,minutes*60,RunningUntil(time+int64 minutes*minute))
        refresh time
    do tick.Tick.Add(fun _ -> refresh (now()))
    static member Minutes(text:string) =
        match Int32.TryParse(text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture) with
        | true,n when n>=1 && n<=1440 -> Some n
        | _ -> None
    member _.Changed = changed.Publish
    member _.Reading = reading
    member _.Start(minutes:int) =
        if minutes<1 || minutes>1440 then invalidArg "minutes" "Expected 1 to 1440 minutes."
        start FocusPhase.Countdown minutes
    member _.Pomodoro() = start FocusPhase.Work 25
    member _.Pause() =
        let time = now()
        match position with
        | Some(phase,duration,RunningUntil due) when due>time -> position <- Some(phase,duration,PausedFor(due-time))
        | _ -> ()
        refresh time
    member _.Resume() =
        let time = now()
        match position with
        | Some(phase,duration,PausedFor remaining) -> position <- Some(phase,duration,RunningUntil(time+remaining))
        | _ -> ()
        refresh time
    member _.Refresh() = refresh (now())
    member _.Stop() =
        tick.Stop()
        position <- None
        show None
    interface IDisposable with
        member _.Dispose() = tick.Dispose()
