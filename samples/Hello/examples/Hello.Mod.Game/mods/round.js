hook("score.award.v1", () => {
    const multiplier = game("round") === "final" ? 2 : 1;
    return proceed() * multiplier;
});
