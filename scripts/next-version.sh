#!/usr/bin/env bash
# Computes the semantic version of a build from git tags (vX.Y.Z) and Conventional Commits.
#   scripts/next-version.sh            next release version for HEAD (the tag's version if HEAD is tagged)
#   scripts/next-version.sh --current  latest vX.Y.Z tag version (0.0.0 if none)
set -euo pipefail

if [ "$(git rev-parse --is-shallow-repository)" = "true" ]; then
  echo "next-version: shallow clone; fetch full history and tags (actions/checkout fetch-depth: 0)" >&2
  exit 1
fi

semver_tags() { git tag --list 'v*' | grep -E '^v[0-9]+\.[0-9]+\.[0-9]+$' | sort -V || true; }

# Latest tag reachable from HEAD; tags on other branches do not count.
last_tag=""
while read -r tag; do
  [ -n "$tag" ] || continue
  if git merge-base --is-ancestor "$tag^{commit}" HEAD 2>/dev/null; then
    last_tag="$tag"
  fi
done < <(semver_tags)

current="${last_tag#v}"
current="${current:-0.0.0}"

if [ "${1:-}" = "--current" ]; then
  echo "$current"
  exit 0
fi

head_tag=$(git tag --points-at HEAD --list 'v*' | grep -E '^v[0-9]+\.[0-9]+\.[0-9]+$' | sort -V | tail -n1 || true)
if [ -n "$head_tag" ]; then
  echo "${head_tag#v}"
  exit 0
fi

range="HEAD"
[ -n "$last_tag" ] && range="$last_tag..HEAD"

bump="patch"
while IFS= read -r -d '' message; do
  message="${message#$'\n'}" # git terminates each entry with a newline after the NUL
  subject="${message%%$'\n'*}"
  if [[ "$subject" =~ ^[a-zA-Z]+(\([^\)]*\))?!: ]] || grep -qE '^BREAKING[ -]CHANGE:' <<<"$message"; then
    bump="major"
    break
  fi
  if [[ "$subject" =~ ^feat(\([^\)]*\))?: ]]; then
    bump="minor"
  fi
done < <(git log --format='%B%x00' "$range")

IFS=. read -r major minor patch <<<"$current"
case "$bump" in
  major) major=$((major + 1)); minor=0; patch=0 ;;
  minor) minor=$((minor + 1)); patch=0 ;;
  *) patch=$((patch + 1)) ;;
esac
echo "$major.$minor.$patch"
