#!/usr/bin/env bash
# Decides for the Release workflow what to build: writes version, publish and notes to GITHUB_OUTPUT, or nothing
# when there is nothing to do. A version is published as soon as main has a number that isn't published yet, so the
# number is raised with the last change for a version. A later merge tries again what failed.
set -euo pipefail

fail() { echo "::error::$*"; exit 1; }

version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
number='^[0-9]+\.[0-9]+\.[0-9]+$'
[[ $version =~ $number ]] || fail "The version in Directory.Build.props is '$version', which isn't like 0.4.0."

publish=true
if [[ $GITHUB_EVENT_NAME == pull_request ]]; then publish=false
elif [[ $GITHUB_REF != refs/heads/main ]]; then fail "Only main can be published."; fi

released=$(gh api --paginate "repos/$GH_REPO/releases" --jq '.[].tag_name')
notes=true
if grep -qxF "v$version" <<<"$released"; then
  if [[ $publish == true ]]; then echo "$version is already published."; exit 0; fi
  # Only a rehearsal. It needs a number above the published one, which an update can go to.
  version="${version%.*}.$((${version##*.} + 1))"
  notes=false
else
  # Installed copies would never move to a lower number.
  newest=$(sed -n 's/^v\([0-9]*\.[0-9]*\.[0-9]*\)$/\1/p' <<<"$released" | sort -V | tail -n 1)
  if [[ -n $newest && $(printf '%s\n' "$newest" "$version" | sort -V | tail -n 1) != "$version" ]]; then
    fail "$version is lower than $newest, which is already published."
  fi
  first=$(tr -d '\r' <CHANGELOG.md | sed -n 's/^## //p' | head -n 1)
  [[ $first == "$version" ]] || fail "The version is $version, but CHANGELOG.md begins with '$first'."
fi

echo "Building $version, publish: $publish"
printf 'version=%s\npublish=%s\nnotes=%s\n' "$version" "$publish" "$notes" >>"$GITHUB_OUTPUT"
