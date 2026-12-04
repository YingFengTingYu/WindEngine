module CoinAwardRules

open System
open System.Numerics
open WindEngine.Mod

type private AwardRule = { Points: int; Bonus: int }

let mutable private pending : AwardRule list = []
let mutable private balance = BigInteger.Zero

let Initialize () =
#if NET11_0
    let bonus = 9
#else
    let bonus = 6
#endif
    pending <- List.replicate 3 { Points = 10; Bonus = bonus }

[<ModCallback("score.award.v1")>]
let Award (points: int) =
    let original = Convert.ToInt32(ModApi.Proceed())
    let award =
        match pending with
        | rule :: rest when rule.Points = points ->
            pending <- rest
            original + rule.Bonus
        | _ -> original
    let value = BigInteger(award)
    balance <- (balance <<< 1) + (value <<< 136) + value
    award

[<ModCallback("score.label")>]
let Checkpoint (saved: string) =
    if saved.Length <> 0 then
        balance <- BigInteger(ReadOnlySpan<byte>(Convert.FromHexString(saved)), isUnsigned = true, isBigEndian = true)
    Convert.ToHexString(balance.ToByteArray(isUnsigned = true, isBigEndian = true))
