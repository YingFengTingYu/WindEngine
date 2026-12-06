from math import ceil


class Backpack:
    def __init__(self, coins):
        self.coins = coins
        self.items = {}
        self.declined = 0

    def buy(self, item, quantity):
        cost = prices[item] * quantity
        if quantity >= 3:
            cost = int(ceil(cost * 0.75))
        if cost > self.coins:
            self.declined += 1
            return
        self.items[item] = self.items.get(item, 0) + quantity
        self.coins -= cost


prices = {"potion": 9, "torch": 4, "map": 17}
orders = [
    [("potion", 2), ("torch", 3), ("map", 2)],
    [("map", 1), ("torch", 1), ("potion", 1)],
]
backpack = Backpack(50)


def run_turn(turn):
    for item, quantity in orders[turn]:
        backpack.buy(item, quantity)
    return backpack.coins
