"""What the Release workflow decides, with a made-up answer of GitHub. Needs bash, and PowerShell 7 for the notes."""
import os
import pathlib
import re
import shutil
import subprocess
import tempfile
import unittest

TOOLS = pathlib.Path(__file__).resolve().parent


class Release(unittest.TestCase):
    def setUp(self):
        self.folder = pathlib.Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.folder)
        (self.folder / 'tools').mkdir()
        for name in ('release-version.sh', 'release-notes.ps1'):
            shutil.copy(TOOLS / name, self.folder / 'tools')
        self.write('gh', '#!/bin/sh\ncat "$(dirname "$0")/releases"\n')
        (self.folder / 'gh').chmod(0o755)

    def write(self, name, text):
        (self.folder / name).write_text(text, 'utf-8', newline='\n')

    def decide(self, version, test, *releases, event='push', changelog=None):
        """releases: the newest first, a test version with a t behind it. Gives what was written, or the error."""
        self.write('Directory.Build.props', f'<Version>{version}</Version>\n<TestVersion>{test}</TestVersion>\n')
        self.write('CHANGELOG.md', '# Changes\n' + ''.join(f'\n## {v}\n\n- New\n' for v in changelog or [version]))
        self.write('releases', ''.join(f"v{r.rstrip('t')} {str(r.endswith('t')).lower()}\n" for r in releases))
        self.write('out', '')
        done = subprocess.run(['bash', 'tools/release-version.sh'], cwd=self.folder, capture_output=True, encoding='utf-8', env=os.environ | {
            'PATH': f"{self.folder}{os.pathsep}{os.environ['PATH']}", 'GITHUB_OUTPUT': str(self.folder / 'out'),
            'GH_REPO': 'x/y', 'GITHUB_REF': 'refs/heads/main', 'GITHUB_EVENT_NAME': event})
        if done.returncode:
            return done.stdout
        return dict(line.split('=', 1) for line in (self.folder / 'out').read_text('utf-8').splitlines())

    def test_a_normal_version_tells_all_since_the_last_normal_one(self):
        self.assertEqual(self.decide('0.8.2', 'false', '0.8.1t', '0.8.0t', '0.7.9'),
                         {'version': '0.8.2', 'publish': 'true', 'notes': 'true', 'test': 'false', 'since': '0.7.9', 'tests': '0.8.1 0.8.0'})

    def test_a_test_version_tells_what_is_new_in_it(self):
        self.assertEqual(self.decide('0.8.1', 'true', '0.8.0t', '0.7.9'),
                         {'version': '0.8.1', 'publish': 'true', 'notes': 'true', 'test': 'true', 'since': '0.8.0', 'tests': '0.8.0'})

    def test_the_first_version_has_none_before_it(self):
        self.assertEqual(self.decide('0.1.0', 'false')['since'], '')

    def test_a_number_is_never_below_a_published_one_of_either_kind(self):
        self.assertIn('0.8.0 is lower than 0.8.1', self.decide('0.8.0', 'false', '0.8.1t', '0.7.9'))

    def test_a_published_number_is_not_published_again_as_the_other_kind(self):
        self.assertEqual(self.decide('0.8.1', 'false', '0.8.1t', '0.7.9'), {})
        self.assertEqual(self.decide('0.8.1', 'false', '0.8.1t', '0.7.9', event='pull_request')['version'], '0.8.2')

    def test_the_newest_normal_version_always_stays_where_installed_copies_look(self):
        tests = [f'0.8.{n}t' for n in range(9, 0, -1)]
        self.assertEqual(self.decide('0.8.9', 'true', *tests[1:], '0.7.9')['publish'], 'true')
        self.assertIn('Publish a normal version first', self.decide('0.8.10', 'true', *tests, '0.7.9'))
        self.assertEqual(self.decide('0.8.10', 'false', *tests, '0.7.9')['publish'], 'true')

    def test_a_test_version_does_not_overtake_one_that_never_came_out(self):
        for event in ('push', 'pull_request'):
            self.assertIn('0.7.10 is in CHANGELOG.md but never came out',
                          self.decide('0.8.0', 'true', '0.7.9', event=event, changelog=['0.8.0', '0.7.10', '0.7.9']))
        # One for everybody brings its changes along.
        self.assertEqual(self.decide('0.8.0', 'false', '0.7.9', changelog=['0.8.0', '0.7.10', '0.7.9'])['publish'], 'true')
        # Nor is anything held up by what came out, or by a number from long ago.
        self.assertEqual(self.decide('0.8.1', 'true', '0.8.0t', '0.7.9', changelog=['0.8.1', '0.8.0', '0.7.9', '0.7.8'])['publish'], 'true')

    def test_the_kind_has_to_be_said_clearly(self):
        self.assertIn('It has to be true or false', self.decide('0.8.1', 'yes', '0.7.9'))

    def notes(self, *options):
        self.write('CHANGELOG.md', '# Changes\n\n## 0.8.2\n\n- Third\n\n## 0.8.1\n\n- Second\n\n## 0.7.9\n\n- First\n')
        subprocess.run(['pwsh', '-NoProfile', '-File', 'tools/release-notes.ps1', '-Version', '0.8.2', '-Out', 'notes.md', *options],
                       cwd=self.folder, check=True)
        return (self.folder / 'notes.md').read_text('utf-8')

    def test_the_notes_tell_of_the_test_versions_in_between(self):
        text = self.notes('-Since', '0.7.9', '-Tests', '0.8.1 0.8.0')
        self.assertIn('- Third\n\n### Before that, in the test version 0.8.1\n\n- Second\n', text)
        self.assertNotIn('First', text)
        self.assertNotIn("isn't out for everybody", text)
        self.assertIn('downloads this version by itself', text)

    def test_the_notes_call_nothing_else_a_test_version(self):
        for tests in ('', '0.8.0'):
            text = self.notes('-Since', '0.7.9', '-Tests', tests)
            self.assertIn('- Third\n\n### Also new, from 0.8.1\n\n- Second\n', text)
            self.assertNotIn('test version', text)

    def test_the_notes_promise_no_files_that_are_missing(self):
        self.assertIn('win-arm64', self.notes())
        text = self.notes('-WithoutArm:$true')
        self.assertNotIn('win-arm64', text)
        self.assertIn('no files of its own', text)

    def test_the_notes_of_a_test_version_say_so(self):
        text = self.notes('-Since', '0.8.1', '-Test:$true')
        self.assertTrue(text.startswith('This is a test version'))
        self.assertIn('Get test versions', text)
        self.assertNotIn('Second', text)


class Workflow(unittest.TestCase):
    """When the jobs of release.yml run. GitHub offers no way to try that, so its few words are put into Python's here."""
    TEXT = (TOOLS.parent / '.github/workflows/release.yml').read_text('utf-8')

    def runs(self, job, without_arm=None, publish='true', **results):
        its = re.search(rf'^  {job}:\n(.*?)(?=^  \S|\Z)', self.TEXT, re.M | re.S)[1]
        when = re.search(r'^    if: (?:>-\n((?:      .*\n)+)|(.*)\n)', its, re.M)
        words = ' '.join((when[1] or when[2]).split())
        words = re.sub(r"needs\.([\w-]+)\.result", lambda m: repr(results.get(m[1].replace('-', '_'), 'success')), words)
        for one, other in {'needs.version.outputs.publish': repr(publish), 'needs.version.outputs.version': "'1.2.3'", '!cancelled()': 'True',
                           '!inputs.without_arm': f'(not {without_arm})', 'inputs.without_arm': str(without_arm), '&&': 'and', '||': 'or'}.items():
            words = words.replace(one, other)
        return bool(eval(words, {'__builtins__': {}}))

    def test_a_usual_release_needs_everything(self):
        for chosen in (None, False):
            self.assertTrue(self.runs('publish', chosen))
            self.assertTrue(self.runs('tests-arm64', chosen) and self.runs('try-arm64', chosen))
            for job in ('tests', 'try', 'tests_arm64', 'try_arm64'):
                for result in ('failure', 'cancelled', 'skipped', ''):
                    self.assertFalse(self.runs('publish', chosen, **{job: result}), (job, result))
            self.assertFalse(self.runs('publish', chosen, publish='false'))

    def test_without_ARM_all_the_rest_is_still_needed(self):
        self.assertFalse(self.runs('tests-arm64', True) or self.runs('try-arm64', True))
        self.assertTrue(self.runs('publish', True, tests_arm64='skipped', try_arm64='skipped'))
        for job in ('tests', 'try'):
            for result in ('failure', 'cancelled', 'skipped', ''):
                self.assertFalse(self.runs('publish', True, tests_arm64='skipped', try_arm64='skipped', **{job: result}), (job, result))
        self.assertFalse(self.runs('publish', True, publish='false'))

    def test_ARM_is_only_left_out_when_somebody_ticks_the_box(self):
        self.assertRegex(self.TEXT, r'without_arm:\n(        .*\n)*?        default: false\n')


if __name__ == '__main__':
    unittest.main()
