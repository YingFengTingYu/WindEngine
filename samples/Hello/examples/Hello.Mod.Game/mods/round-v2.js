hook("score.award.v1", () => {
    const multiplier = game("round") === "final" ? 3 : 1;
    return proceed() * multiplier;
});
