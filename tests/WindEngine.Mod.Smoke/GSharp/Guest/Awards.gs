package GSharpAwards

import System
import System.IO
import WindEngine.Mod

data struct Scoring(Points int32, Bonus int32)

public shared class Awards {
    private var visits int32
    private var bonus int32

    @ModEntry
    public func Load() {
        bonus = int32.Parse(File.ReadAllText("bonus.txt"))
    }

    @ModCallback("gsharp.award")
    public func Award(points int32) int32 {
        visits += 1
        return Convert.ToInt32(ModApi.Proceed()) + Calculate(points, visits, bonus)
    }

    public func Calculate(points int32, visit int32, bonus int32) int32 {
        let scoring = Scoring(points, bonus)
        let rule = scoring with { Bonus = scoring.Bonus + 1 }
        let (basePoints, extra) = (rule.Points, rule.Bonus)
        let weights = slice[int32]{basePoints, extra, visit}
        var total = 0
        for value in weights[1..] {
            total += value
        }
        return total + basePoints * ScoreMultiplier()
    }
}
