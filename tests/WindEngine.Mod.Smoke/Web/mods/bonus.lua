local values = {"wind", "engine"}
table.insert(values, string.lower("MOD"))
assert(table.concat(values, "-") == "wind-engine-mod")
assert(string.sub(string.upper(values[1]), 1, 3) == "WIN")
assert(math.sqrt(81) == 9 and math.floor(2.75) == 2)
assert(io == nil and os == nil and debug == nil and require == nil and loadfile == nil)
local flags = 0
for _, bit in ipairs({1, 2, 4}) do
    flags = bit32.bor(flags, bit)
end
assert(flags == 7 and tonumber(tostring(flags)) == flags)

hook("score.award.v1", function()
    return proceed() + game("bonus")
end)
