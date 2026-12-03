hook("score.award.v1", function()
    return proceed() + game("bonus") + 1
end)
