"""Build the Hand Over Hand release zip.

One plugin, one entry. Written with python's zipfile because Compress-Archive writes backslashes in
the entry names and bsdtar sets data descriptors, and older Windows Explorer refuses both.

Usage: python tools/pack.py <version>
"""
import hashlib, os, re, sys, zipfile

if len(sys.argv) < 2:
    sys.exit("usage: pack.py <version>")
ver = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.dirname(here)
out = os.path.join(os.path.expanduser("~"), "Downloads", "SailwindHandOverHand-v%s.zip" % ver)

dll = os.path.join(repo, "src", "SailwindHandOverHand", "bin", "Release", "net472", "SailwindHandOverHand.dll")
entry = "BepInEx/plugins/SailwindHandOverHand/SailwindHandOverHand.dll"
assert os.path.exists(dll), dll

# The zip is named after the version given here, so the source must say the same version and the DLL must be
# newer than every source file. Otherwise an old build ships under a new name.
src = os.path.join(repo, "src", "SailwindHandOverHand")
with open(os.path.join(src, "Plugin.cs"), encoding="utf-8") as f:
    m = re.search(r'PluginVersion\s*=\s*"([^"]+)"', f.read())
assert m and m.group(1) == ver, "Plugin.cs PluginVersion is %s, not %s" % (m.group(1) if m else "missing", ver)
newest = max(os.path.getmtime(os.path.join(d, n)) for d, _, ns in os.walk(src)
             if os.sep + "bin" not in d and os.sep + "obj" not in d
             for n in ns if n.endswith((".cs", ".csproj")))
assert os.path.getmtime(dll) >= newest, "the Release DLL is older than the source; build it first"

with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as dst:
    dst.write(dll, entry)

BACKSLASH = chr(92)
with zipfile.ZipFile(out) as z:
    for i in z.infolist():
        assert BACKSLASH not in i.filename, "backslash in path: " + i.filename
        # bit 3 = data descriptor; older Windows Explorer refuses those
        assert not (i.flag_bits & 0x08), "data descriptor set on " + i.filename
    assert z.testzip() is None
    assert entry in z.namelist(), "missing " + entry
    print("%s: %d entries, %d bytes" % (out, len(z.namelist()), os.path.getsize(out)))
    print("  %-62s %8d  md5 %s" % (entry, z.getinfo(entry).file_size, hashlib.md5(z.read(entry)).hexdigest()))
