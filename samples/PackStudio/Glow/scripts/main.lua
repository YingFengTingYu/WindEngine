hook("score.award.v1", function(points)
    return proceed() + game("score.bonus")
end)
