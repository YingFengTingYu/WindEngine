module FSharpAwards

open WindEngine.Mod

type ScoreBand =
    | Training of int
    | Final of int

let band points factors =
    match factors with
    | _ :: second :: _ when points > 0 -> Final second
    | first :: _ -> Training first
    | [] -> Training 1

[<ModCallback("score.award.v1")>]
let award (points: int) =
    let factors = [0; 2 + points % 2] |> List.map (fun value -> value + 1)
    let original = System.Convert.ToInt32(ModApi.Proceed())
    match band points factors with
    | Training minimum -> max minimum original
    | Final factor -> original * factor
