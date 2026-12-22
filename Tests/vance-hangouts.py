"""
In-game check of Mr. Vance's hangouts and favours (Based Content/MotelRoom/VanceHangouts, VanceFavours): the night talks on his
mattress, the daily gift, the escalating hints (Donna's missed-night texts, the due talk, the harvest, the wrong order), "Tonight.",
and the favours (toenails, letters from 1994, harvest, trash bags, the tooth). Drives a running test slot over the ScheduleMCP
bridge and reads the Based log lines. Every check prints PASS or FAIL.

Needs a Debug build of Based and a fresh test save 5. The run makes the player own the Motel Room, completes the cellar and the
tunnel and sets the story with the console steps of the parts (`baseddiag site=motelroom hangout|favour ...`).

    python _wt-Based-x/Tests/vance-hangouts.py [--slot mptest]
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
Run, s1 = _hall.Run, _hall.s1

SITE = "site=motelroom"
FLOOR = -2.4
SEWER_FLOOR = -7.5
MATTRESS = (-73.2, FLOOR + 1.1, 84.0)
FEET = (-72.5, FLOOR + 1.1, 84.6)
SHELF = (-69.6, FLOOR + 1.1, 85.2)
BUCKET = (-73.0, FLOOR + 1.1, 85.2)
PORCH = (-57.2, 1.75, 73.9)
HARVEST = (-47.5, SEWER_FLOOR + 1.1, 92.3)


def hang(r, text, wait=1.0):
    return r.cmd("baseddiag %s hangout %s" % (SITE, text), wait=wait)


def fav(r, text, wait=1.0):
    return r.cmd("baseddiag %s favour %s" % (SITE, text), wait=wait)


def story(r, text, wait=1.0):
    return r.cmd("baseddiag %s story %s" % (SITE, text), wait=wait)


def say(r, mark, what, timeout=8):
    """The text a baseddiag command of the parts answered with (the log line after 'baseddiag: ')."""
    return r.wait_line(mark, r"baseddiag: " + what, timeout)


def errors_since(r, mark):
    return [l for l in r.lines(mark) if "[Based]" in l and any(w in l for w in ("error", "Error", "Exception")) and "Vance" in l]


def nails(r, slot, start):
    """Toenails, cut by hand (tunnel stage 2 done, before stage 3)."""
    s1(slot, "tp", *map(str, FEET))
    r.check("his feet are a place to cut", r.wait_line(start, r"Vance favours: his feet are a place to cut at", 12) is not None)
    fav(r, "give trimmers")
    mark = r.mark()
    fav(r, "nails")
    r.check("the cutting starts with ten nails on", r.wait_line(mark, r"Vance nails: the cutting starts at .* with 0 of 10 off", 8) is not None)
    time.sleep(1.2)
    r.shot("hangouts-nails")

    def click(nail, times=1):
        for _ in range(times):
            fav(r, "nail %d" % nail, wait=.7)
    click(-1)
    r.check("a click beside the nails cuts nothing", r.wait_line(mark, r"Vance nails: a click beside the nails", 4) is not None)
    click(1)
    click(0, 2)
    r.check("a small nail falls at one click", r.wait_line(mark, r"Vance nails: nail 1 is off, 1 of 10", 4) is not None)
    r.check("a big nail only tears at the first two", r.wait_line(mark, r"Vance nails: nail 0 tears, 2 of 3", 4) is not None and not r.lines(mark, r"Vance nails: nail 0 is off"))
    # Out in the middle and back in: what is cut stays cut.
    fav(r, "stop")
    r.check("stopping keeps what is cut", r.wait_line(mark, r"Vance nails: stopped .* with 1 of 10 off", 8) is not None)
    r.check("the mouse, the view and the hands come back", r.wait_line(mark, r"Vance nails: the mouse, the view and the hands are back", 8) is not None)
    time.sleep(1.5)
    mark = r.mark()
    fav(r, "nails")
    r.check("he goes on where he stopped", r.wait_line(mark, r"Vance nails: the cutting starts at .* with 1 of 10 off", 8) is not None)
    time.sleep(1.2)
    click(0, 3)
    for nail in (2, 3, 4, 6, 7, 8, 9):
        click(nail)
    r.shot("hangouts-nails-one-left")
    click(5, 3)
    r.check("all ten nails are off", r.wait_line(mark, r"Vance nails: nail \d+ is off, 10 of 10", 6) is not None, r.lines(mark, r"Vance nails: nail")[-1:])
    r.check("the host marks the nails", r.wait_line(mark, r"Vance story: Nails done", 30) is not None)
    r.check("the player gets the mouse and the hands back", r.wait_line(mark, r"Vance nails: the mouse, the view and the hands are back", 12) is not None)
    mark = r.mark()
    s1(slot, "tp", *map(str, SHELF))
    jar = r.wait_line(mark, r"Vance favours: the nail jar stands on the shelf, label day", 15)
    r.check("a jar with today's date stands on his shelf", jar is not None, jar)
    time.sleep(1.0)
    r.shot("hangouts-nailjar")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--only", choices=["nails"], help="only this part, set up by the scene jump")
    a = ap.parse_args()
    r = Run(a.slot)
    if a.only == "nails":
        scenes = importlib.util.spec_from_file_location("vance_scenes", os.path.join(_here, "vance-scenes.py"))
        module = importlib.util.module_from_spec(scenes)
        scenes.loader.exec_module(module)
        start = r.mark()
        module.jump(r, a.slot, 1 + next(i for i, s in enumerate(module.SCENES) if s.title == "Zehennägel"), "ogkush")
        nails(r, a.slot, start)
        trouble = errors_since(r, start)
        r.check("no errors", not trouble, trouble[:3])
        return r.summary()
    start = r.mark()

    # Setup: the cellar and the tunnel stand, Donna has her rent, the story is in chapter 1.
    r.cmd("setowned motelroom", wait=1.0)
    r.cmd("baseddiag %s phase cellar:complete" % SITE, wait=3.0)
    r.check("the finished cellar stands", r.wait_line(start, r"Motel cellar liner built", 30) is not None)
    r.cmd("baseddiag %s tunnel set 3" % SITE, wait=3.0)
    r.cmd("baseddiag %s secret story donna.motel-cellar 3" % SITE, wait=1.5)
    hang(r, "reset all")
    hang(r, "chapter 1")
    r.cmd("settime 1200", wait=.5)

    # 1. Donna's missed-night texts: three stages, then silence.
    for stage in (1, 2, 3):
        mark = r.mark()
        hang(r, "donna")
        r.check("Donna's missed-night text %d goes out" % stage, r.wait_line(mark, r"missed-night text %d of 3 goes out" % stage, 6) is not None)
    mark = r.mark()
    hang(r, "donna")
    r.check("after the third text Donna stays silent", r.wait_line(mark, r"the vendor stays silent", 6) is not None)

    # 2. A night talk: only at night, once per night, with the host's yes.
    mark = r.mark()
    hang(r, "status")
    day = say(r, mark, r"hangout: talk for \S+ now 0, due 1")
    r.check("by day there is no talk to hear, talk 1 is due", day is not None, day)
    r.cmd("settime 2300", wait=1.0)
    s1(a.slot, "tp", *map(str, MATTRESS))
    time.sleep(3)
    mark = r.mark()
    hang(r, "status")
    night = say(r, mark, r"hangout: talk for \S+ now 1, due 1")
    r.check("at night talk 1 can be heard", night is not None, night)
    mark = r.mark()
    hang(r, "sit")
    r.check("the host lets him hear talk 1", r.wait_line(mark, r"'talk' \(1\) from the host for .*: yes, heard", 8) is not None)
    r.check("the scene starts", r.wait_line(mark, r"Vance scene: 'talk 1' starts", 6) is not None)
    r.check("his lines show one after another", len(r.lines(mark, r"Vance scene: line '")) >= 1 or r.wait_line(mark, r"Vance scene: line '", 8) is not None)
    r.check("the talk ends and the player is free", r.wait_line(mark, r"Vance scene: the player is free again", 60) is not None)
    r.check("talk 1 has all of its lines", len(r.lines(mark, r"Vance scene: line '")) == 4, len(r.lines(mark, r"Vance scene: line '")))
    mark = r.mark()
    story(r, "status")
    r.check("talk 1 is a milestone", say(r, mark, r"vance story: .*milestones \[.*Talk1", 6) is not None)
    mark = r.mark()
    hang(r, "sit")
    r.check("no second talk the same night", r.wait_line(mark, r"Vance hangouts: nothing to hear", 6) is not None)

    # 3. A player who did not hear what the world had may sit and hear it.
    hang(r, "marks")
    mark = r.mark()
    hang(r, "sit")
    r.check("a player who missed talk 1 hears it later", r.wait_line(mark, r"'talk' \(1\) from the host for .*: yes, caught-up", 8) is not None)
    r.wait_line(mark, r"Vance scene: the player is free again", 60)

    # 4. The daily gift: once a day.
    r.cmd("settime 1200", wait=.5)
    mark = r.mark()
    hang(r, "gift")
    r.check("the first gift of the day comes", r.wait_line(mark, r"Vance hangouts: the daily gift is 1 x based_", 8) is not None)
    mark = r.mark()
    hang(r, "gift")
    r.check("a second gift the same day is refused", r.wait_line(mark, r"'gift' for .* refused: given-today", 8) is not None)

    # 5. The hints grow with the number of times they were given.
    hang(r, "chapter 2")
    hang(r, "mark Talk1")
    hang(r, "nextnight")
    for stage, text in enumerate(("The mattress gets cold", "I saved you the dry side", "Tonight. Sit with me")):
        hang(r, "hint talk %d" % stage)
        mark = r.mark()
        hang(r, "line")
        r.check("due talk, day stage %d" % (stage + 1), say(r, mark, r"hangout line: entry '" + re.escape(text), 6) is not None)
    hang(r, "hint talk 0")
    r.cmd("settime 2300", wait=.8)
    mark = r.mark()
    hang(r, "line")
    r.check("due talk at night always shows the last stage", say(r, mark, r"hangout line: entry 'Tonight\. Sit with me", 6) is not None)
    r.cmd("settime 1200", wait=.5)
    hang(r, "mark Talk2")
    for stage, text in enumerate(("You sell my sweat", "Come down where the wall weeps", "West arm, at night")):
        hang(r, "hint harvest %d" % stage)
        mark = r.mark()
        hang(r, "line")
        r.check("harvest hint, stage %d" % (stage + 1), say(r, mark, r"hangout line: entry '" + re.escape(text), 6) is not None)
    for stage, text in enumerate(("Wrong. Tastes like a Tuesday", "Backwards. My jars", "The jars, Landlord. Oldest first", "He only shakes his head")):
        hang(r, "hint order %d" % stage)
        mark = r.mark()
        hang(r, "mixline wrong")
        r.check("wrong order, stage %d" % (stage + 1), say(r, mark, r"hangout mixline wrong: '.*" + re.escape(text), 6) is not None)
    mark = r.mark()
    hang(r, "mixline right")
    r.check("the right mix before the harvest and the letters says only 'Not yet.' and a hint", say(r, mark, r"hangout mixline right: '(Not yet|Noch nicht)\. ", 6) is not None)

    # 6. Letters from 1994 (chapter 2 opens: Donna texts, five envelopes lie on her porch).
    mailmark = r.mark()
    mark = mailmark
    fav(r, "mailout")
    r.check("Donna texts about the letters", r.wait_line(mark, r"Found a box of old mail for Room One", 8) is not None)
    r.check("the letters are out", r.wait_line(mark, r"Vance story: MailOut done", 8) is not None)
    s1(a.slot, "tp", *map(str, PORCH))
    r.check("five envelopes lie on Donna's porch", r.wait_line(mailmark, r"Vance favours: the five letters lie at", 12) is not None)
    mark = r.mark()
    fav(r, "take")
    r.check("taking them gives the quest item", r.wait_line(mark, r"based_vance_letters added to the inventory", 8) is not None)
    mark = r.mark()
    fav(r, "letters")
    r.check("he eats the letters, the host marks them", r.wait_line(mark, r"Vance story: Mail done", 8) is not None)
    r.check("the letters leave the inventory", r.wait_line(mark, r"he ate the letters \(1 taken from the inventory\)", 8) is not None)

    # 7. The harvest in the west arm at night.
    mark = r.mark()
    r.cmd("settime 2300", wait=1.0)
    s1(a.slot, "tp", *map(str, HARVEST))
    built = r.wait_line(mark, r"Vance favours: he waits in the west arm at", 15)
    r.check("he waits in the west arm at night", built is not None, built)
    r.check("a figure of him stands there", built is not None and "figure built" in built, built)
    s1(a.slot, "tp", "-47.5", str(SEWER_FLOOR + 1.1), "89.6")
    time.sleep(1.5)
    r.shot("hangouts-harvest")
    mark = r.mark()
    fav(r, "harvest")
    r.check("the harvest scene starts", r.wait_line(mark, r"Vance scene: 'harvest' starts", 6) is not None)
    r.check("the harvest ends and the host marks it", r.wait_line(mark, r"Vance story: Harvest done", 40) is not None)
    time.sleep(1.5)
    r.check("he hands over one of each ware", len(r.lines(mark, r"Vance favours: 1 x based_(wallsweat|spoondust|cavecandy) added to the inventory")) == 3)

    # 8. "Tonight." once the talk, the letters and the harvest are done.
    hang(r, "mark Talk2")
    mark = r.mark()
    hang(r, "mixline right")
    r.check("the right mix now gets 'Tonight.'", say(r, mark, r"hangout mixline right: 'Not yet\. Tonight\. When the clock says three-three-three\. Where I dig\.'", 6) is not None)
    r.cmd("baseddiag %s quest mix right" % SITE, wait=2.0)
    mark = r.mark()
    hang(r, "tonight")
    r.check("showing the mix marks 'Tonight.'", r.wait_line(mark, r"Vance story: Tonight done", 8) is not None)

    # 9. Toenails.
    nails(r, a.slot, start)

    # 10. Trash bags (chapter 4) and the tooth.
    hang(r, "chapter 4")
    fav(r, "give bags 7")
    mark = r.mark()
    fav(r, "trash 3")
    r.check("three bags are eaten", r.wait_line(mark, r"baseddiag: favour trash 3: yes fed:3", 8) is not None)
    mark = r.mark()
    fav(r, "trash 4")
    r.check("only two more are wanted, then he is full", r.wait_line(mark, r"baseddiag: favour trash 4: yes fed:2", 8) is not None)
    r.check("five bags mark the trash", r.wait_line(mark, r"Vance story: Trash done", 8) is not None)
    mark = r.mark()
    hang(r, "morning")
    r.check("the morning after, a tooth lies in his bucket", r.wait_line(mark, r"Vance story: Tooth done", 8) is not None)
    s1(a.slot, "tp", *map(str, BUCKET))
    r.check("the tooth is shown in the bucket", r.wait_line(start, r"Vance favours: a tooth lies in his bucket", 12) is not None)
    mark = r.mark()
    fav(r, "tooth")
    r.check("taking the tooth marks it and gives the item", r.wait_line(mark, r"Vance story: ToothTaken done", 8) is not None and r.wait_line(mark, r"based_vance_tooth added to the inventory", 8) is not None)

    # 11. Asleep he only snores and offers no talk.
    hang(r, "chapter 5")
    hang(r, "asleep 1")
    mark = r.mark()
    hang(r, "status")
    r.check("while he sleeps there is no talk", say(r, mark, r"hangout: talk for \S+ now 0", 6) is not None)
    mark = r.mark()
    hang(r, "line")
    r.check("while he sleeps his line is a snore", say(r, mark, r"hangout line: entry 'Hnnn", 6) is not None)
    hang(r, "asleep 0")

    r.check("no hangout or favour errors in the log", not errors_since(r, start), errors_since(r, start)[:3])
    r.summary()


if __name__ == "__main__":
    main()
