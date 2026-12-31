import unittest
from datetime import datetime, timezone

from downloads import STEP, own_downloads, people, settled, tag_at

RELEASES = [{'tag_name': f'v{n}', 'published_at': f'2026-12-2{n}T10:00:00Z'} for n in (3, 1, 2)]


def files(setup, portable, sums):
    return {'OmniGraft-1.0.0-win-x64-Setup.exe': setup, 'OmniGraft-1.0.0-win-x64-portable.zip': portable,
            'SHA256SUMS.txt': sums, 'releases.win.json': 900, 'OmniGraft-1.0.0-full.nupkg': 50}


def job(name='try', conclusion='success', step=STEP, result='success'):
    return {'name': name, 'conclusion': conclusion, 'steps': [{'name': step, 'conclusion': result, 'completed_at': 'T'}]}


class Downloads(unittest.TestCase):
    def test_only_downloads_by_people_count(self):
        self.assertEqual(people(files(4, 2, 2), 2), 0)
        self.assertEqual(people(files(8, 3, 2), 2), 5)

    def test_each_kind_of_processor_has_files_of_its_own(self):
        both = files(8, 3, 2) | {'OmniGraft-1.0.0-win-arm64-Setup.exe': 6, 'OmniGraft-1.0.0-win-arm64-portable.zip': 1}
        self.assertEqual(people(both, 2), 5 + 4 + 0)

    def test_the_installer_under_its_fixed_name_counts_too(self):
        # Our workflow never downloads that one, so only those who fetch every file are taken out.
        self.assertEqual(people(files(8, 3, 2) | {'OmniGraft-Setup.exe': 7}, 2), 5 + 5)

    def test_the_workflow_never_downloads_a_test_version(self):
        self.assertEqual(tag_at([*RELEASES, {'tag_name': 'v4', 'published_at': '2026-12-24T10:00:00Z', 'prerelease': True}], '2026-12-29T10:00:00Z'), 'v3')

    def test_a_count_is_never_below_zero(self):
        # GitHub's counters are some time behind, and somebody can fetch only the checksums.
        self.assertEqual(people(files(0, 0, 0), 3), 0)
        self.assertEqual(people(files(3, 5, 4), 0), 1)

    def test_the_workflow_downloads_the_newest_release_of_its_time(self):
        self.assertEqual(tag_at(RELEASES, '2026-12-22T10:00:00Z'), 'v2')
        self.assertEqual(tag_at(RELEASES, '2026-12-29T10:00:00Z'), 'v3')
        self.assertIsNone(tag_at(RELEASES, '2026-12-01T10:00:00Z'))

    def test_own_downloads_are_those_that_worked(self):
        self.assertEqual(list(own_downloads([job(), job(conclusion='failure'), job(name='package')])), ['T', 'T'])
        self.assertEqual(list(own_downloads([job(conclusion='failure', result='failure'), job(conclusion='skipped')])), [])

    def test_a_renamed_step_is_noticed(self):
        with self.assertRaises(SystemExit):
            list(own_downloads([job(step='Download')]))

    def test_own_downloads_are_kept_a_day_after_the_next_release(self):
        self.assertEqual(settled(RELEASES, datetime(2026, 12, 24, 9, tzinfo=timezone.utc)), {'v1'})
        self.assertEqual(settled(RELEASES, datetime(2026, 12, 24, 11, tzinfo=timezone.utc)), {'v1', 'v2'})
        self.assertEqual(settled(RELEASES, datetime(2026, 12, 1, tzinfo=timezone.utc)), set())


if __name__ == '__main__':
    unittest.main()
