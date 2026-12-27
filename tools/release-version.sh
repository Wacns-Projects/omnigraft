#!/usr/bin/env bash
# Decides for the Release workflow what to build: writes version, publish, notes, test, since and tests to GITHUB_OUTPUT, or nothing
# when there is nothing to do. A version is published as soon as main has a number that isn't published yet, so the
# number is raised with the last change for a version. A later merge tries again what failed.
set -euo pipefail

fail() { echo "::error::$*"; exit 1; }

version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
number='^[0-9]+\.[0-9]+\.[0-9]+$'
[[ $version =~ $number ]] || fail "The version in Directory.Build.props is '$version', which isn't like 0.4.0."

# Only people who chose them get test versions.
test=$(sed -n 's:.*<TestVersion>\(.*\)</TestVersion>.*:\1:p' Directory.Build.props)
[[ $test == true || $test == false ]] || fail "TestVersion in Directory.Build.props is '$test'. It has to be true or false."

publish=true
if [[ $GITHUB_EVENT_NAME == pull_request ]]; then publish=false
elif [[ $GITHUB_REF != refs/heads/main ]]; then fail "Only main can be published."; fi

# The newest first, each with "true" when it is a test version.
all=$(gh api --paginate "repos/$GH_REPO/releases" --jq '.[] | "\(.tag_name) \(.prerelease)"')
released=$(cut -d ' ' -f 1 <<<"$all")
highest() { sed -n "s/^v\([0-9]*\.[0-9]*\.[0-9]*\) $1\$/\1/p" <<<"$all" | sort -V | tail -n 1; }
newest=$(highest '.*')
# The test versions that came out, for the notes.
tests=$(sed -n 's/^v\([0-9]*\.[0-9]*\.[0-9]*\) true$/\1/p' <<<"$all" | paste -sd ' ')
# What the notes tell about begins after this one. Most people skip the test versions, so theirs is told once more.
if [[ $test == true ]]; then since=$newest; else since=$(highest false); fi
notes=true
if grep -qxF "v$version" <<<"$released"; then
  if [[ $publish == true ]]; then echo "$version is already published."; exit 0; fi
  # Only a rehearsal. It needs a number above the published one, which an update can go to.
  version="${version%.*}.$((${version##*.} + 1))"
  notes=false
else
  # Installed copies would never move to a lower number.
  if [[ -n $newest && $(printf '%s\n' "$newest" "$version" | sort -V | tail -n 1) != "$version" ]]; then
    fail "$version is lower than $newest, which is already published."
  fi
  # Installed copies only look at the 10 newest releases, and leave out the test versions among them.
  if [[ $test == true ]] && ! head -n 9 <<<"$all" | grep -q ' false$'; then
    fail "There are 9 test versions since the last normal one. With another one, nobody else would find that. Publish a normal version first."
  fi
  # A normal version whose run failed, or was replaced while it waited, could never come out after a higher one. For everybody
  # else a later normal version has its changes, but a test version would leave them without.
  if [[ $test == true ]]; then
    for left in $(tr -d '\r' <CHANGELOG.md | sed -n 's/^## \([0-9]*\.[0-9]*\.[0-9]*\)[[:blank:]]*$/\1/p'); do
      if [[ $left != "$version" && $(printf '%s\n' "${newest:-0.0.0}" "$left" "$version" | sort -V | sed -n 2p) == "$left" ]] && ! grep -qxF "v$left" <<<"$released"; then
        fail "$left is in CHANGELOG.md but never came out, and after the test version $version it no longer could. Publish $left first, or put its part into that of $version."
      fi
    done
  fi
  first=$(tr -d '\r' <CHANGELOG.md | sed -n 's/^## //p' | head -n 1)
  [[ $first == "$version" ]] || fail "The version is $version, but CHANGELOG.md begins with '$first'."
fi

echo "Building $version, publish: $publish, test version: $test"
printf 'version=%s\npublish=%s\nnotes=%s\ntest=%s\nsince=%s\ntests=%s\n' "$version" "$publish" "$notes" "$test" "$since" "$tests" >>"$GITHUB_OUTPUT"
