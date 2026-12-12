#!/usr/bin/env python3
"""Reads a STEP file with Open CASCADE and prints the machining-relevant geometry as JSON.

Usage: step_features.py path/to/file.step

Output (lengths in inches):
  {"engine": "...", "parts": [{"name", "instances", "boundingBoxIn": [x, y, z], "volumeIn3",
    "stockVolumeIn3", "removedVolumeIn3", "surfaceAreaIn2", "minInternalRadiusIn",
    "holes": [{"diameterIn", "depthIn", "through", "count", "direction": [x, y, z]}],
    "floors": [{"depthIn", "areaIn2", "count", "direction": [x, y, z]}],
    "accessDirections": [[x, y, z], ...]}], "warnings": [...]}

The API runs this as a separate process, so a bad file cannot take the API down with it.
It reads one local file and writes to stdout. It makes no network calls.
"""
import json
import math
import sys

from OCP.Bnd import Bnd_Box
from OCP.BRepAdaptor import BRepAdaptor_Surface
from OCP.BRepBndLib import BRepBndLib
from OCP.BRepClass3d import BRepClass3d_SolidClassifier
from OCP.BRepGProp import BRepGProp
from OCP.BRep import BRep_Tool
from OCP.GeomAbs import GeomAbs_Cylinder, GeomAbs_Plane
from OCP.gp import gp_Dir, gp_Lin, gp_Pnt
from OCP.BRepClass import BRepClass_FaceClassifier
from OCP.IntCurvesFace import IntCurvesFace_ShapeIntersector
from OCP.GProp import GProp_GProps
from OCP.IFSelect import IFSelect_RetDone
from OCP.STEPCAFControl import STEPCAFControl_Reader
from OCP.TCollection import TCollection_ExtendedString
from OCP.TDataStd import TDataStd_Name
from OCP.collections import Sequence_TDF_Label as TDF_LabelSequence
from OCP.TDF import TDF_Label
from OCP.TDocStd import TDocStd_Document
from OCP.TopAbs import TopAbs_FACE, TopAbs_IN, TopAbs_REVERSED, TopAbs_SOLID, TopAbs_VERTEX
from OCP.TopExp import TopExp_Explorer
from OCP.TopoDS import TopoDS
from OCP.XCAFDoc import XCAFDoc_DocumentTool, XCAFDoc_ShapeTool

MM_PER_IN = 25.4
LIN_TOL = 1e-3      # mm
ANG_TOL = 1e-4


def inches(mm):
    return round(mm / MM_PER_IN, 4)


def vec(d):
    return (d.X(), d.Y(), d.Z())


def dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def unit_key(v):
    """A direction rounded so that equal directions compare equal; -0.0 becomes 0.0."""
    return tuple(round(c, 3) + 0.0 for c in v)


def faces_of(shape):
    ex = TopExp_Explorer(shape, TopAbs_FACE)
    while ex.More():
        yield TopoDS.Face(ex.Current())
        ex.Next()


def vertices_of(shape):
    ex = TopExp_Explorer(shape, TopAbs_VERTEX)
    while ex.More():
        p = BRep_Tool.Pnt_s(TopoDS.Vertex(ex.Current()))
        yield (p.X(), p.Y(), p.Z())
        ex.Next()


def area_of(face):
    props = GProp_GProps()
    BRepGProp.SurfaceProperties_s(face, props)
    return props.Mass()


def inside(solid, point):
    c = BRepClass3d_SolidClassifier(solid, gp_Pnt(*point), LIN_TOL)
    return c.State() == TopAbs_IN


def analyze_solid(solid):
    box = Bnd_Box()
    BRepBndLib.AddOptimal_s(solid, box, False, False)
    lo, hi = box.CornerMin(), box.CornerMax()
    x0, y0, z0, x1, y1, z1 = lo.X(), lo.Y(), lo.Z(), hi.X(), hi.Y(), hi.Z()
    size = (x1 - x0, y1 - y0, z1 - z0)

    vol = GProp_GProps()
    BRepGProp.VolumeProperties_s(solid, vol)
    volume = abs(vol.Mass())
    surf = GProp_GProps()
    BRepGProp.SurfaceProperties_s(solid, surf)
    stock = size[0] * size[1] * size[2]

    verts = list(vertices_of(solid))
    cylinders = {}   # (axis line, radius) -> spans
    floors = {}
    candidates = []
    hole_groups = []
    min_internal_radius = None

    for face in faces_of(solid):
        surface = BRepAdaptor_Surface(face, True)
        kind = surface.GetType()
        reversed_face = face.Orientation() == TopAbs_REVERSED

        if kind == GeomAbs_Cylinder:
            if not reversed_face:
                continue                      # material is inside the cylinder: a boss or outside radius
            cyl = surface.Cylinder()
            r = cyl.Radius()
            axis = cyl.Axis()
            d = vec(axis.Direction())
            o = vec(axis.Location())
            # Make the direction canonical so both halves of a split hole land in one group.
            if (d[2], d[1], d[0]) < (0, 0, 0) and max(abs(c) for c in d) > 0:
                first = next(c for c in (d[2], d[1], d[0]) if abs(c) > ANG_TOL)
                if first < 0:
                    d = (-d[0], -d[1], -d[2])
            t0 = dot(o, d)
            foot = (o[0] - t0 * d[0], o[1] - t0 * d[1], o[2] - t0 * d[2])   # axis point nearest the origin
            key = (unit_key(d), tuple(round(c, 2) for c in foot), round(r, 3))
            u_span = surface.LastUParameter() - surface.FirstUParameter()
            # V runs along the cylinder's own axis from its own origin.
            sign = 1.0 if dot(vec(axis.Direction()), d) > 0 else -1.0
            v_a = t0 + sign * surface.FirstVParameter()
            v_b = t0 + sign * surface.LastVParameter()
            g = cylinders.setdefault(key, {"d": d, "foot": foot, "r": r, "angle": 0.0, "lo": math.inf, "hi": -math.inf})
            g["angle"] += u_span
            g["lo"] = min(g["lo"], v_a, v_b)
            g["hi"] = max(g["hi"], v_a, v_b)

        elif kind == GeomAbs_Plane:
            n = vec(surface.Plane().Axis().Direction())
            if reversed_face:
                n = (-n[0], -n[1], -n[2])
            p = surface.Plane().Location()
            height = dot((p.X(), p.Y(), p.Z()), n)
            top = max(dot(v, n) for v in verts) if verts else height
            depth = top - height
            if depth > 10 * LIN_TOL:          # the part rises above this face: maybe a pocket floor or a step
                candidates.append((face, surface, n, depth))

    holes = {}
    for g in cylinders.values():
        if g["angle"] < 2 * math.pi - 0.01:
            # A concave partial cylinder is an inside corner: it limits the cutter diameter.
            if min_internal_radius is None or g["r"] < min_internal_radius:
                min_internal_radius = g["r"]
            continue
        d, foot, r = g["d"], g["foot"], g["r"]
        probe = 0.75 * r + 10 * LIN_TOL       # clears a drill point cone at the bottom of a blind hole

        def at(t):
            return (foot[0] + t * d[0], foot[1] + t * d[1], foot[2] + t * d[2])

        closed_lo = inside(solid, at(g["lo"] - probe))
        closed_hi = inside(solid, at(g["hi"] + probe))
        through = not closed_lo and not closed_hi
        # The tool comes in from the open end. A hole closed at both ends is an internal cavity.
        if through:
            direction = unit_key(d)
        elif closed_lo and not closed_hi:
            direction = unit_key(d)
        elif closed_hi and not closed_lo:
            direction = unit_key((-d[0], -d[1], -d[2]))
        else:
            direction = unit_key(d)
        key = (round(2 * r, 3), round(g["hi"] - g["lo"], 2), through, direction if not through else tuple(abs(c) for c in direction))
        h = holes.setdefault(key, {"diameterIn": inches(2 * r), "depthIn": inches(g["hi"] - g["lo"]),
                                   "through": through, "count": 0, "direction": list(direction)})
        h["count"] += 1
        hole_groups.append(g)

    # A floor is a flat face a cutter can reach straight down its normal. Pocket walls fail that test
    # (the opposite wall is in the way) and so do flat hole bottoms, which belong to the hole.
    shooter = IntCurvesFace_ShapeIntersector()
    shooter.Load(solid, LIN_TOL)
    for face, surface, n, depth in candidates:
        props = GProp_GProps()
        BRepGProp.SurfaceProperties_s(face, props)
        area = props.Mass()
        c = props.CentreOfMass()
        centre = (c.X(), c.Y(), c.Z())
        if any(_on_axis(centre, g) and area <= math.pi * g["r"] ** 2 * 1.01 for g in hole_groups):
            continue
        samples = _sample_points(face, surface)
        if not samples:
            continue
        clear = 0
        for pt in samples:
            start = gp_Pnt(pt[0] + n[0] * 10 * LIN_TOL, pt[1] + n[1] * 10 * LIN_TOL, pt[2] + n[2] * 10 * LIN_TOL)
            shooter.Perform(gp_Lin(start, gp_Dir(*n)), 0.0, 1e9)
            if shooter.NbPnt() == 0:
                clear += 1
        if clear * 2 <= len(samples):
            continue
        key = (unit_key(n), round(depth, 2))
        f = floors.setdefault(key, {"n": n, "depth": depth, "area": 0.0, "count": 0})
        f["area"] += area
        f["count"] += 1

    access = []
    for h in holes.values():
        if h["direction"] not in access:
            access.append(h["direction"])
    floor_list = []
    for f in sorted(floors.values(), key=lambda f: -f["area"]):
        direction = list(unit_key(f["n"]))
        floor_list.append({"depthIn": inches(f["depth"]), "areaIn2": round(f["area"] / MM_PER_IN ** 2, 4),
                           "count": f["count"], "direction": direction})
        if direction not in access:
            access.append(direction)

    return {
        "boundingBoxIn": [inches(s) for s in size],
        "volumeIn3": round(volume / MM_PER_IN ** 3, 4),
        "stockVolumeIn3": round(stock / MM_PER_IN ** 3, 4),
        "removedVolumeIn3": round(max(stock - volume, 0.0) / MM_PER_IN ** 3, 4),
        "surfaceAreaIn2": round(surf.Mass() / MM_PER_IN ** 2, 4),
        "minInternalRadiusIn": None if min_internal_radius is None else inches(min_internal_radius),
        "holes": sorted(holes.values(), key=lambda h: (-h["diameterIn"], -h["depthIn"])),
        "floors": floor_list,
        "accessDirections": access,
    }


def _on_axis(point, g):
    """True when the point lies on the axis of a hole group."""
    rel = (point[0] - g["foot"][0], point[1] - g["foot"][1], point[2] - g["foot"][2])
    t = dot(rel, g["d"])
    off = (rel[0] - t * g["d"][0], rel[1] - t * g["d"][1], rel[2] - t * g["d"][2])
    return math.sqrt(dot(off, off)) < 10 * LIN_TOL


def _sample_points(face, surface, n=5):
    """Points spread over the face, skipping the parts of its UV box that the face does not cover."""
    u0, u1 = surface.FirstUParameter(), surface.LastUParameter()
    v0, v1 = surface.FirstVParameter(), surface.LastVParameter()
    points = []
    for i in range(n):
        for j in range(n):
            u = u0 + (u1 - u0) * (i + 0.5) / n
            v = v0 + (v1 - v0) * (j + 0.5) / n
            p = surface.Value(u, v)
            if BRepClass_FaceClassifier(face, p, LIN_TOL).State() == TopAbs_IN:
                points.append((p.X(), p.Y(), p.Z()))
    return points


def label_name(label):
    name = TDataStd_Name()
    if label.FindAttribute(TDataStd_Name.GetID_s(), name):
        return name.Get().ToExtString().strip()
    return ""


def collect_parts(label, parts, order):
    """Walks the assembly tree and counts how many times each part is used."""
    if XCAFDoc_ShapeTool.IsAssembly_s(label):
        children = TDF_LabelSequence()
        XCAFDoc_ShapeTool.GetComponents_s(label, children, False)
        for i in range(1, children.Length() + 1):
            child = children.Value(i)
            ref = child
            if XCAFDoc_ShapeTool.IsReference_s(child):
                ref = TDF_Label()
                XCAFDoc_ShapeTool.GetReferredShape_s(child, ref)
            collect_parts(ref, parts, order)
        return
    tag = label.Tag()
    key = (label.Father().Tag(), tag)
    if key not in parts:
        parts[key] = {"label": label, "instances": 0}
        order.append(key)
    parts[key]["instances"] += 1


def main(path):
    doc = TDocStd_Document(TCollection_ExtendedString("step"))
    reader = STEPCAFControl_Reader()
    reader.SetNameMode(True)
    if reader.ReadFile(path) != IFSelect_RetDone:
        raise ValueError("Open CASCADE could not read the file as STEP.")
    if not reader.Transfer(doc):
        raise ValueError("Open CASCADE could not convert the STEP data to solids.")

    tool = XCAFDoc_DocumentTool.ShapeTool_s(doc.Main())
    roots = TDF_LabelSequence()
    tool.GetFreeShapes(roots)
    parts, order = {}, []
    for i in range(1, roots.Length() + 1):
        collect_parts(roots.Value(i), parts, order)

    result, warnings = [], []
    for key in order:
        entry = parts[key]
        shape = XCAFDoc_ShapeTool.GetShape_s(entry["label"])
        name = label_name(entry["label"]) or f"Part {len(result) + 1}"
        solids = []
        ex = TopExp_Explorer(shape, TopAbs_SOLID)
        while ex.More():
            solids.append(TopoDS.Solid(ex.Current()))
            ex.Next()
        if not solids:
            warnings.append(f"{name}: no solid body found, so no features were measured.")
            result.append({"name": name, "instances": entry["instances"]})
            continue
        if len(solids) > 1:
            warnings.append(f"{name}: {len(solids)} solid bodies in one part; only the largest was measured.")
            solids.sort(key=lambda s: -abs(_volume(s)))
        result.append({"name": name, "instances": entry["instances"], **analyze_solid(solids[0])})

    if not result:
        raise ValueError("The STEP file holds no parts.")
    return {"engine": "Open CASCADE", "parts": result, "warnings": warnings}


def _volume(solid):
    p = GProp_GProps()
    BRepGProp.VolumeProperties_s(solid, p)
    return p.Mass()


if __name__ == "__main__":
    if len(sys.argv) != 2:
        print(json.dumps({"error": "Usage: step_features.py file.step"}))
        sys.exit(2)
    try:
        print(json.dumps(main(sys.argv[1])))
    except Exception as ex:   # the caller reads the JSON error, not a stack trace
        print(json.dumps({"error": str(ex) or type(ex).__name__}))
        sys.exit(1)
