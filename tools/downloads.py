"""Counts how often people downloaded OmniGraft: the installer and the portable copy, from GitHub's own counters.

GitHub counts every download, also those that nobody asked for, so these are taken out:
- The Release workflow downloads the installer of the version before, to try the update. Its runs say how often.
- Whatever fetches every file of a release, such as a robot or our own check of the files, also fetches the list of
  checksums. People hardly ever do, so each download of that list takes away one of each file.
Updates aren't counted, as one PC downloads many. The result is therefore a little too low rather than too high.

usage: downloads.py <folder>   reads own.json there, if there is one, and writes own.json, downloads.json and details.json
"""
import json
import pathlib
import subprocess
import sys
from datetime import datetime, timedelta, timezone

STEP = 'Download the packages and the version before'
# Trials of the update on 25 December 2026, in runs of another workflow. Trials since then take the files of a run instead.
TRIALS = {'v0.7.11': 1, 'v0.7.12': 4, 'v0.7.13': 1}


def people(files, own):
    """Of one release. files: name -> downloads. own: how often our workflow downloaded its installer."""
    whole = files.get('SHA256SUMS.txt', 0)
    ours = {name: own for name in files if name.endswith('-win-x64-Setup.exe')}
    return sum(max(0, count - whole - ours.get(name, 0)) for name, count in files.items()
               if name.endswith(('-Setup.exe', '-portable.zip')))


def tag_at(releases, moment):
    """The newest release at that time, which is the one the workflow downloads. It is never a test version. Times are ISO texts in UTC."""
    before = [r for r in releases if r['published_at'] <= moment and not r.get('prerelease')]
    return max(before, key=lambda r: r['published_at'])['tag_name'] if before else None


def own_downloads(jobs):
    """When our workflow downloaded an installer."""
    for job in jobs:
        if job['name'] != 'try' or job['conclusion'] in (None, 'skipped', 'cancelled'):
            continue
        steps = [s for s in job['steps'] if s['name'] == STEP]
        if not steps and job['conclusion'] == 'success':
            raise SystemExit(f"The step '{STEP}' is gone from release.yml, so our own downloads can't be counted.")
        yield from (s['completed_at'] for s in steps if s['conclusion'] == 'success')


def settled(releases, now):
    """Tags whose own downloads no longer change: a newer release has been out for more than a day."""
    day = (now - timedelta(days=1)).strftime('%Y-%m-%dT%H:%M:%SZ')
    newest = tag_at(releases, day)
    dates = {r['tag_name']: r['published_at'] for r in releases}
    return {t for t, d in dates.items() if newest and d < dates[newest]}


def api(path, items):
    """All pages, one object a line."""
    done = subprocess.run(['gh', 'api', '--paginate', path, '--jq', f'{items}[] | tojson'],
                          capture_output=True, encoding='utf-8')
    if done.returncode:
        raise SystemExit(f'GitHub did not answer {path}: {done.stderr.strip()}')
    return [json.loads(line) for line in done.stdout.splitlines() if line]


def main(folder):
    now = datetime.now(timezone.utc)
    kept = folder / 'own.json'
    known = json.loads(kept.read_text('utf-8')) if kept.exists() else {}
    repo = 'repos/{owner}/{repo}'
    releases = [r for r in api(f'{repo}/releases?per_page=100', '.') if not r['draft']]
    if not releases:
        raise SystemExit('There are no releases.')

    own = {r['tag_name']: known.get(r['tag_name'], 0) for r in releases}
    fresh = [r for r in releases if r['tag_name'] not in known]
    for release in fresh:
        own[release['tag_name']] = 0
    if fresh:
        since = min(r['published_at'] for r in fresh)
        # A run can begin before a release and download after it.
        since = (datetime.fromisoformat(since) - timedelta(hours=6)).strftime('%Y-%m-%dT%H:%M:%SZ')
        for run in api(f'{repo}/actions/workflows/release.yml/runs?per_page=100&created=%3E%3D{since}', '.workflow_runs'):
            for moment in own_downloads(api(f"{repo}/actions/runs/{run['id']}/jobs?filter=all&per_page=100", '.jobs')):
                tag = tag_at(releases, moment)
                if tag and tag not in known:
                    own[tag] += 1

    each = {r['tag_name']: people({a['name']: a['download_count'] for a in r['assets']},
                                     own[r['tag_name']] + TRIALS.get(r['tag_name'], 0)) for r in releases}
    total = sum(each.values())
    done = settled(releases, now)

    def write(name, value):
        (folder / name).write_text(json.dumps(value, indent=1) + '\n', 'utf-8')
    write('own.json', {t: n for t, n in own.items() if t in done})
    write('downloads.json', {'schemaVersion': 1, 'label': 'downloads', 'message': f'{total:,}', 'color': 'blue'})
    write('details.json', {'date': now.strftime('%Y-%m-%d'), 'total': total, 'releases': each})
    print(f'{total} downloads by people, of {len(releases)} releases')


if __name__ == '__main__':
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    main(pathlib.Path(sys.argv[1]))
