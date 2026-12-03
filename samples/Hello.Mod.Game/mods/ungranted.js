hook("score.award.v1", () => {
    const bonus = game("bonus");
    return proceed() + bonus;
});
