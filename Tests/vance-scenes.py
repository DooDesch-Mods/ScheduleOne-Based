"""
Mr. Vance's whole story as a list of scenes to play one after another in a running test client. Each jump puts the story, the
hour, the hotbar and the player where the scene starts; the player then plays it with mouse and keys.

    python Tests/vance-scenes.py --slot mptest3 --list
    python Tests/vance-scenes.py --slot mptest3 --scene 1      jump to scene 1
    python Tests/vance-scenes.py --slot mptest3 --next         jump to the scene after the last one
    python Tests/vance-scenes.py --slot mptest3 --again        set the current scene up again
    python Tests/vance-scenes.py --slot mptest3 --walk [--from 5]   every scene in turn, with a picture of each

The slot runs a Debug build of Based. The current scene is kept in Tests/out/scenes-<slot>.txt. A jump EMPTIES THE HOTBAR of the
save and changes its story. Every jump checks the state it set and prints PASS or FAIL; the hint for the player follows as HINT.
"""
import argparse
import importlib.util
import os
import re
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1, OUT = _hall.Run, _hall.s1, _hall.OUT

SITE = "baseddiag site=motelroom "
CASH = 25000
# The bridge places the middle of the body, so these lie about a metre above the floors.
FLOOR, SEWER = -1.35, -6.4
TROUBLE = r"\[error\]|Exception|Game sound .* not loaded"

# Every milestone in story order; a scene names the last one that is done.
ORDER = ["Talk1", "Nails", "MailOut", "Talk2", "Mail", "Harvest", "Tonight", "Trip1", "Talk3", "Trash", "Tooth", "ToothTaken",
         "Trip2", "Talk4", "Talk5", "Trip3", "Talk6"]
VANCE = (-72.2, FLOOR, 84.4)
FACE = (-72.55, -.95, 85.85)
BRICKS = (-53.8, -6.7, 90.45)
WEST = (-44.5, SEWER, 91.8)


class Scene:
    def __init__(self, title, hint, at, yaw, chapter, done=None, tunnel=3, quest=3, rent=3, hour=2300, items=(), before=(), after=(),
                 without=(), sure=None, look=None):
        self.title, self.hint, self.at, self.yaw, self.chapter, self.done = title, hint, at, yaw, chapter, done
        self.tunnel, self.quest, self.rent, self.hour, self.items = tunnel, quest, rent, hour, items
        self.before, self.after, self.without, self.sure = before, after, without, sure
        # What the player's eyes start on; his face for every scene that starts in front of him.
        self.look = look or (FACE if at == VANCE else None)


MIX = "quest mix right"
SCENES = [
    Scene("Erster Weg in den Keller",
          "Du stehst oben an der Kellertreppe. Geh runter. Unten erschrickt dich Vance: Kreischen, flackernde Lampe, Kamerawackeln. Danach sprich mit ihm bis „And if I pay?“. Mach dabei die Taschenlampe an: Unten flackert sie und geht aus, oben geht sie wieder an.",
          (-69.0, 1.7, 81.15), 270, 0, tunnel=0, quest=0, rent=0, hour=2100, look=(-72.0, -.4, 81.16), after=["secret scare reset"], sure=("secret scare status", r"done here=False")),
    Scene("Donnas Miete",
          "Du stehst vor dem Motelbüro. Klopf an, Donna kommt heraus. Zahl ihr die 1.994 Dollar Miete, dann erzähl es Vance im Keller.",
          (-57.3, 1.75, 76.3), 270, 0, tunnel=0, quest=0, rent=1, hour=1200, look=(-59.06, 2.1, 76.34)),
    Scene("Erste Nacht auf der Matratze",
          "Setz dich zu ihm auf die Matratze. Achte auf Kamera, Untertitel, Atmen und Schmatzen.",
          VANCE, 342, 1, tunnel=0, quest=0),
    Scene("Der Eimer",
          "Leg 3 Produkte in den Eimer rechts neben ihm. Der Eimer schwappt über, die Fliegen steigen hoch, er schnüffelt, leckt und nimmt sie an.",
          VANCE, 342, 1, "Talk1", tunnel=0, quest=0, items=["give {p} 20", "give {p} 6"]),
    Scene("Zehennägel",
          "Schneid ihm mit der Schere die Zehennägel. Jeder Nagel fliegt weg und klirrt, der letzte nimmt etwas mit. Danach steht ein Glas mit Datum in seinem Regal.",
          VANCE, 342, 1, "Talk1", tunnel=2, quest=0, items=["give trimmers 1", "give {p} 15"]),
    Scene("Der Durchbruch",
          "Der Tunnel ist fast fertig, am Ende stehen noch Ziegel. Geh hin: drei Schläge, dann kommt die Wand runter. Dahinter liegt das Flugblatt.",
          (-59.0, -4.6, 88.0), 45, 1, "Nails", quest=0, look=(-57.2, -6.1, 89.6), sure=("quest status", r"pick-ups built: Flyer")),
    Scene("Drei Gläser und das Lied",
          "Nimm die drei Gläser aus seinem Regal. Der Zettel mit dem Lied liegt im Westarm der Kanalisation.",
          (-70.6, FLOOR, 84.4), 40, 2, "MailOut", quest=2, hour=1200),
    Scene("Der Anruf um 3:33",
          "Gleich klingelt dein Handy: Room One. Geh ran und lies, was er sagt. Der Anruf hat keine Stimme, nur Text.",
          (-71.0, 1.0, 77.0), 0, 2, "MailOut", hour=2300, before=["quest call reset"], after=["quest call now"]),
    Scene("Zweite Nacht",
          "Setz dich wieder zu ihm auf die Matratze.",
          VANCE, 342, 2, "MailOut"),
    Scene("Briefe von 1994",
          "Fünf Briefe liegen auf dem Tisch auf Donnas Veranda. Nimm sie und bring sie Vance. Er isst sie, die Fetzen fliegen.",
          (-57.2, 1.75, 73.9), 200, 2, "Talk2", hour=1200, look=(-57.65, 1.75, 72.2), after=["story mark MailOut"], sure=("favour status", r"places .*Letters.*, nails")),
    Scene("Ernte im Westarm",
          "Vance wartet im Westarm. Hilf ihm bei der Ernte: er leckt, spuckt und bricht die Wand auf. Du bekommst von jeder Ware eine.",
          WEST, 275, 2, "Mail", items=["give flashlight 1"], sure=("favour status", r"places .*Harvest.*, nails")),
    Scene("Die richtige Mischung",
          "Du hast die Vigil-Mischung dabei. Sprich mit ihm und zeig sie ihm. Er sagt „Tonight.“ Nimm sie hier noch nicht selbst.",
          VANCE, 342, 2, "Harvest", items=[MIX]),
    Scene("Reise 1: das Motel",
          "Nimm die Vigil-Mischung: Schlucken, Stille, dann der Schlag. Warte eine Welle ab (nach etwa 10 Sekunden): Bild, Ton, Herzschlag, Stimmen. Mit gehaltener V-Taste siehst du deine Figur. Dann folge den Strichen neben seiner Matratze, der Eingang saugt dich ein.",
          VANCE, 342, 2, "Tonight", items=[MIX]),
    Scene("Dritte Nacht",
          "Setz dich zu ihm. Er redet über deine Reise.",
          VANCE, 342, 3, "Trip1"),
    Scene("Er hat Hunger",
          "Sprich mit ihm und gib ihm die fünf Müllsäcke.",
          VANCE, 342, 4, "Talk3", items=["give trashbag 5"]),
    Scene("Der Zahn im Eimer",
          "Im Eimer liegt am Morgen danach ein Zahn. Nimm ihn und schau dir auch das neue Icon im Inventar an.",
          VANCE, 342, 4, "Tooth", hour=800, sure=("favour status", r"places .*Tooth.*, nails")),
    Scene("Reise 2: die Spielzeugstadt",
          "Nimm die Mischung, den Zahn hast du dabei. Die Striche führen in die Kanalisation. Achte auf die Spieluhr, den Wind und das Rathaus.",
          (-57.2, -5.6, 89.6), 70, 4, "ToothTaken", look=BRICKS, items=[MIX, "favour give tooth"]),
    Scene("Vierte Nacht",
          "Setz dich zu ihm. Er redet über das Rathaus.",
          VANCE, 342, 4, "Trip2"),
    Scene("Fünfte Nacht",
          "Setz dich zu ihm. Danach ist der Weg zur Gemeinde offen.",
          VANCE, 342, 5, "Talk4"),
    Scene("Reise 3: die Gemeinde",
          "Nimm die Mischung und folge den Strichen zur Tür rechts vor dir, die Taschenlampe hilft. In der Kirche entscheidest du: wecken oder schlafen lassen. Geh nach vorn, dann drehen sich alle Köpfe zu dir. Achte auf Kerzen, Grollen und das Aufwachen.",
          (37.0, -8.04, 72.6), 30, 5, "Talk5", items=[MIX, "give flashlight 1"]),
    Scene("Letzte Nacht",
          "Setz dich ein letztes Mal zu ihm. Diese Fassung gilt nach „Wecken“.",
          VANCE, 342, 5, "Trip3", after=["story choice wake"]),
    Scene("Leere Roben und Kobold",
          "Im Westarm liegen die leeren Roben, zwischen ihnen brennen noch Kerzen. Danach kommt der Kobold zu dir und schenkt dir eine von Vances Waren.",
          WEST, 270, 5, "Talk6", items=["give flashlight 1"], after=["story choice wake", "trip robes", "reward goblin deploy"], sure=("trip status", r"robes (?!none)")),
    Scene("Der Thron",
          "Nimm die Mischung und setz dich auf den Müllthron. Der King jagt dich, du hast rund vier Sekunden Vorsprung. In einem der 14 Tunnel fällt Licht durch einen offenen Gullydeckel: Leiter hoch, dann behältst du alles. Erwischt er dich, wachst du ohne deine Sachen im Müllcontainer auf, sie liegen im Müllsack vorm Thron.",
          (48.5, -7.9, 72.05), 90, 5, "Talk6", items=[MIX, "give baseballbat 1", "give {p} 5"], after=["story choice wake"]),
    Scene("Vigil über der Erde",
          "Du stehst im Hippie-Lager. Nimm die Mischung und nimm den Baseballschläger in die Hand. Er sieht aus wie eine Schrotflinte, die Leute am Feuer tragen Vances Kopf, die Gemeinde steht hinter dir. Gib den Gestalten etwa 30 Sekunden.",
          (97.0, 4.96, -129.0), 80, 5, "Talk6", hour=1700, items=[MIX, "give baseballbat 1"], after=["story choice wake"]),
]

BREACH = 1 + next(i for i, scene in enumerate(SCENES) if scene.title == "Der Durchbruch")
CALL = 1 + next(i for i, scene in enumerate(SCENES) if "quest call now" in scene.after)
KING = 1 + next(i for i, scene in enumerate(SCENES) if scene.title.startswith("Reise 3"))


def diag(r, text, wait=.3):
    return r.cmd(SITE + text, wait=wait)


def let_him_finish(r):
    """Waits while a talk with Mr. Vance still holds the player's camera; a jump would tear the player out of it."""
    until = time.time() + 90
    while time.time() < until:
        state = [line for line in r.lines((r.g.log_path(), 0), "Vance scene: ") if "' starts, " in line or "player is free again" in line]
        if not state or "player is free again" in state[-1]:
            return
        time.sleep(1.0)
    r.note("a talk still runs after 90 s, jumping anyway")


def jump(r, slot, number, product):
    """Sets scene `number` (from 1) up; True when every state it needs is there."""
    scene = SCENES[number - 1]
    let_him_finish(r)
    start = r.mark()
    r.note("scene %d of %d: %s" % (number, len(SCENES), scene.title))

    # What the scene before may still run: a trip, a talk, a call, the Vigil, forced places.
    diag(r, "trip reset", 1.5)
    diag(r, "quest spawn clear")
    diag(r, "favour show clear")

    # The world the story needs, only where it is missing.
    r.cmd("setowned motelroom", wait=.6)
    if "stage=Complete" not in "".join(diag(r, "secret scare status")):
        diag(r, "phase cellar:complete", 3.0)
    diag(r, "secret story donna.motel-cellar %d" % scene.rent, .5)

    # The story, from its start up to the last milestone before this scene.
    diag(r, "hangout reset all", .5)
    done = ORDER[:ORDER.index(scene.done) + 1] if scene.done else []
    diag(r, "tunnel set %d" % scene.tunnel, 1.5)
    diag(r, "quest step %d" % scene.quest)
    if scene.chapter:
        diag(r, "story chapter %d" % scene.chapter)
    if done:
        diag(r, "story mark " + " ".join(done))
    diag(r, "story heard %d" % sum(1 for d in done if d.startswith("Talk")))
    if "Trip3" in done:
        diag(r, "story choice wake")
    # The call at 3:33 belongs to one scene; after it, it counts as answered.
    if number > CALL:
        diag(r, "quest call answer", .5)
    # The last bricks fall in "Der Durchbruch"; before it they stand, after it the hole is open.
    if number > BREACH:
        diag(r, "story mark Breach")
    else:
        diag(r, "trip juice breach again")
    # He guards his office and strikes for 30 health; the third trip and the throne lie next to it.
    if number >= KING:
        diag(r, "sewerking", .5)
    for command in scene.before:
        diag(r, command, .5)

    # The player: the hour, the place and a hotbar with only what the scene asks for.
    r.cmd("settime %d" % scene.hour, wait=.8)
    s1(slot, "tp", *map(str, scene.at), "--yaw", str(scene.yaw))
    r.cmd("clearinventory", wait=.5)
    # What the scene before did to the player ends with it.
    r.cmd("sethealth 100", wait=.3)
    r.set_cash(CASH)
    for item in scene.items:
        text = item.format(p=product)
        if text.startswith("give "):
            r.cmd(text, wait=.4)
        else:
            diag(r, text, .8)
    time.sleep(2.0)
    if scene.look:
        diag(r, "trip face %g %g %g" % scene.look, .4)
    for command in scene.after:
        diag(r, command, .6)

    mark = r.mark()
    diag(r, "story status", .5)
    line = r.wait_line(mark, r"vance story: chapter \d", 6) or ""
    have = re.search(r"milestones \[([^\]]*)\]", line)
    names = [n.strip() for n in have.group(1).split(",") if n.strip()] if have else []
    ok = re.search(r"chapter %d( \(closed\))?," % scene.chapter, line) is not None and all(d in names for d in done) and not any(o in names for o in ORDER if o not in done and o != "MailOut")
    r.check("scene %d: the story stands before it" % number, ok, line)
    where = s1(slot, "where")
    text = str(where)
    here = where.get("position") if isinstance(where, dict) else None
    r.check("scene %d: the player stands where it starts" % number, here is not None and all(abs(a - b) < 1.2 for a, b in zip(here, scene.at)), here)
    r.note("the player stands at " + text[:160])
    if scene.sure:
        command, pattern = scene.sure
        found = None
        for _ in range(8):
            found = next((l for l in diag(r, command, .5) if re.search(pattern, l)), None)
            if found:
                break
            time.sleep(1.0)
        r.check("scene %d: what it shows is there" % number, found is not None, found or pattern)
    trouble = [l for l in r.lines(start) if re.search(TROUBLE, l)]
    r.check("scene %d: no errors while it was set up" % number, not trouble, trouble[:3])
    print("HINT %d/%d %s: %s" % (number, len(SCENES), scene.title, scene.hint))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--product", default="ogkush")
    ap.add_argument("--from", dest="first", type=int, default=1)
    how = ap.add_mutually_exclusive_group(required=True)
    how.add_argument("--list", action="store_true")
    how.add_argument("--scene", type=int, choices=range(1, len(SCENES) + 1))
    how.add_argument("--next", action="store_true")
    how.add_argument("--again", action="store_true")
    how.add_argument("--walk", action="store_true")
    a = ap.parse_args()
    if a.list:
        for i, scene in enumerate(SCENES, 1):
            print("%2d  %s" % (i, scene.title))
        return 0

    os.makedirs(OUT, exist_ok=True)
    kept = os.path.join(OUT, "scenes-%s.txt" % a.slot)
    now = 0
    if os.path.isfile(kept):
        with open(kept, encoding="utf-8") as f:
            now = int(f.read().strip() or 0)
    r = Run(a.slot)
    if a.walk:
        for number in range(a.first, len(SCENES) + 1):
            jump(r, a.slot, number, a.product)
            time.sleep(1.5)
            r.shot("scene-%02d" % number)
        return r.summary()

    number = a.scene or (now + 1 if a.next else max(1, now))
    if number > len(SCENES):
        print("HINT: scene %d was the last one" % now)
        return 0
    jump(r, a.slot, number, a.product)
    with open(kept, "w", encoding="utf-8") as f:
        f.write(str(number))
    return r.summary()


if __name__ == "__main__":
    raise SystemExit(main())
