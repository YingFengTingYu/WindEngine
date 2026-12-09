hook("score.award.v1", function()
    return proceed() + game("bonus")
end)
