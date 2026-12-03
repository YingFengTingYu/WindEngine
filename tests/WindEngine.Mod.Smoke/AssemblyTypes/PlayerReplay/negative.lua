local first = true
hook("score.award.v1", function()
    local score = proceed() + game("bonus") + 1
    if first then
        first = false
        return -1000 - score
    end
    return score
end)
