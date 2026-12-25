"""Reusable recipes. Metres, Z up, front -Y. Props keep the ground origin."""
import math
import bpy
from build_unity_props_v2 import get_mat, join_objs, make_box, make_cyl, make_rod
from vendor.modelkit import lathe


def palette(colors):
    return {key: get_mat("RM_" + key, tuple((v / 255) ** 2.2 for v in bytes.fromhex(rgb)))
            for key, rgb in colors.items()}


def turned(name, profile, pos, material, segments):
    obj = lathe(name, profile, location=pos, rotation=(90, 0, 0), segments=segments)
    obj.data.materials.append(material)
    return obj


def war_drum(m, faction, segments):
    z = 1.03
    parts = []
    for x in (-.40, .40):
        parts.append(make_box("Foot", (x, 0, .065), (.16, .84, .13), m["elm"]))
        for y in (-.27, .27):
            parts.append(make_box("FootBand", (x, y, .07), (.17, .064, .14), m["iron"]))
            parts.append(make_box("Post", (x, y, .45), (.088, .08, .78), m["elm"]))
            parts.append(make_cyl("Cap", (x, y, .855), .076, .086, m["bronze"], 6, r2=.027))
    for y in (-.27, .27):
        parts.append(make_box("Rail", (0, y, .33), (1.02, .09, .115), m[faction]))
        for x in (-.4, .4):
            parts.append(make_rod("Brace", (x, y, .13), (x*.4, y, .33), .038, m["elm"]))
    parts.append(turned("Shell", [(0,-.238),(.45,-.238),(.513,0),(.45,.238),(0,.238)],
                        (0,0,z), m[faction], segments))
    for sign in (-1, 1):
        for name, radius, depth, width, color in [
                ("Hoop", .482, .219, .075, "iron"), ("Lip", .47, .26, .018, "bronze"),
                ("Skin", .435, .269, .017, "hide"), ("Boss", .093, .28, .008, faction)]:
            parts.append(make_cyl(name, (0, sign*depth, z), radius, width,
                                  m[color], segments, (math.pi/2, 0, 0)))
        for i in range(12):
            t = i * math.pi/6
            parts.append(make_cyl("Tack", (.399*math.sin(t), sign*.283, z+.399*math.cos(t)),
                                  .017, .014, m["bronze"], 5, (math.pi/2, 0, 0)))
    return join_objs(parts, "RM_WarDrum")


RECIPES = {"war_drum": war_drum}
