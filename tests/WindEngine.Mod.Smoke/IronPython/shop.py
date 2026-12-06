from math import ceil

prices = {"potion": 9, "torch": 4, "map": 17}
orders = [
    [("potion", 2), ("torch", 3), ("map", 2)],
    [("map", 1), ("torch", 1), ("potion", 1)],
]
backpack = {"coins": 50, "items": {}, "declined": 0}


def buy(bag, item, quantity):
    cost = prices[item] * quantity
    if quantity >= 3:
        cost = int(ceil(cost * 0.75))
    if cost > bag["coins"]:
        bag["declined"] += 1
        return
    items = bag["items"]
    items[item] = items.get(item, 0) + quantity
    bag["coins"] -= cost


def run_turn(turn):
    for item, quantity in orders[turn]:
        buy(backpack, item, quantity)
    return backpack["coins"]
