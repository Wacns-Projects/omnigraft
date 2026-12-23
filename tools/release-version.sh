#!/usr/bin/env bash
# Decides for the Release workflow what to build: writes version, publish and notes to GITHUB_OUTPUT, or nothing
# when there is nothing to do. The version is raised with the first change for it, so a new number alone isn't a
# release. Only the commit "chore(release): 0.4.0" is.
set -euo pipefail

fail() { echo "::error::$*"; exit 1; }

version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
number='^[0-9]+\.[0-9]+\.[0-9]+$'
[[ $version =~ $number ]] || fail "The version in Directory.Build.props is '$version', which isn't like 0.4.0."

publish=false
if [[ $GITHUB_EVENT_NAME == push ]]; then
  # A pull request's number is added to its title when it is merged.
  named=$(jq -r '.commits[].message | split("\n")[0] | capture("^chore\\(release\\): (?<v>[0-9]+\\.[0-9]+\\.[0-9]+)( \\(#[0-9]+\\))?$").v' "$GITHUB_EVENT_PATH")
  if [[ -z $named ]]; then echo "No release in this push."; exit 0; fi
  [[ $named == "$version" ]] || fail "The title says $named, but Directory.Build.props says $version."
  publish=true
elif [[ $GITHUB_EVENT_NAME == workflow_dispatch ]]; then
  [[ $GITHUB_REF == refs/heads/main ]] || fail "Only main can be published."
  publish=true
fi

released=$(gh api --paginate "repos/$GH_REPO/releases" --jq '.[].tag_name')
notes=true
if grep -qxF "v$version" <<<"$released"; then
  if [[ $publish == true ]]; then fail "$version is already published."; fi
  # Only a rehearsal. It needs a number above the published one, which an update can go to.
  version="${version%.*}.$((${version##*.} + 1))"
  notes=false
fi

echo "Building $version, publish: $publish"
printf 'version=%s\npublish=%s\nnotes=%s\n' "$version" "$publish" "$notes" >>"$GITHUB_OUTPUT"
