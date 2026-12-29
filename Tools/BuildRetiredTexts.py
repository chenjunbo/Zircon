"""Writes Client|ServerLibrary/Envir/Translations/RetiredTexts.cs: hashes of every text an earlier version of the program had
and the present one has not. The texts are saved into Translations/*.ini at each run; an entry equal to an old text was never
edited by the owner, so ConfigReader lets it follow the program (installations before 2026-12-30 have no record of it; newer
ones keep one in *.ini.built, so this needs no further runs). Run from the repository root: python Tools/BuildRetiredTexts.py"""
import re, subprocess, json

ENTRY = re.compile(r'public override string (\w+)\s*\{ get; set; \}\s*=\s*((?:"(?:[^"\\]|\\.)*"\s*\+?\s*)+);')
PART = re.compile(r'"((?:[^"\\]|\\.)*)"')
ESC = {'n': '\n', 'r': '\r', 't': '\t', '"': '"', '\\': '\\', "'": "'", '0': '\0'}

def text(literal):
    return ''.join(re.sub(r'\\(.)', lambda m: ESC[m.group(1)], p) for p in PART.findall(literal))

def saved(value):  # what comes back from the file: a backslash followed by n in the text is read as a line break
    return value.replace('\\n', '\n').replace('\\r', '\r').replace('\\t', '\t')

def fnv(value):
    h = 0xcbf29ce484222325
    for b in saved(value).encode('utf-8'):
        h = ((h ^ b) * 0x100000001b3) & 0xffffffffffffffff
    return format(h, '016x')

def git(*args):
    return subprocess.run(['git', *args], capture_output=True, check=True).stdout.decode('utf-8', 'replace')

for folder, space in (('Client', 'Client.Envir.Translations'), ('ServerLibrary', 'Server.Envir.Translations')):
    path = f'{folder}/Envir/Translations'
    old, now = {}, {}
    for commit in git('log', '--format=%H', '--', path).split():
        for name in git('ls-tree', '-r', '--name-only', commit, '--', path).split():
            kind = name.rsplit('/', 1)[1].split('.')[0]
            if kind not in ('ChineseMessages', 'EnglishMessages'): continue
            for key, literal in ENTRY.findall(git('show', f'{commit}:{name}')):
                old.setdefault(f'{kind}.{key}', set()).add(fnv(text(literal)))
    for name in git('ls-files', path).split():
        kind = name.rsplit('/', 1)[1].split('.')[0]
        if kind in ('ChineseMessages', 'EnglishMessages'):
            for key, literal in ENTRY.findall(open(name, encoding='utf-8-sig').read()):
                now[f'{kind}.{key}'] = fnv(text(literal))
    lines = [f'{k} {" ".join(sorted(v - {now[k]}))}' for k, v in sorted(old.items()) if k in now and v - {now[k]}]
    body = '\n'.join(lines)
    with open(f'{path}/RetiredTexts.cs', 'w', encoding='utf-8', newline='\n') as f:
        f.write(f'''namespace {space}
{{
    /// <summary>Written by Tools/BuildRetiredTexts.py; read by ConfigReader. Each line: a text and the hashes of its earlier wordings.</summary>
    public static class RetiredTexts
    {{
        public const string Lines = @"{body}";
    }}
}}
''')
    print(folder, len(now), 'texts,', len(lines), 'reworded')
