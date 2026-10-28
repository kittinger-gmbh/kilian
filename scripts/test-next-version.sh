#!/usr/bin/env bash
# Tests scripts/next-version.sh against throwaway git repositories.
set -euo pipefail

script="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/next-version.sh"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
failures=0

new_repo() {
  rm -rf "$work/repo"
  git init -q -b main "$work/repo"
  cd "$work/repo"
  git config user.name test
  git config user.email test@example.com
  git config commit.gpgsign false
  git config tag.gpgsign false
}

commit() { git commit -q --allow-empty -m "$1"; }

expect() {
  local name=$1 want=$2 got
  got=$("$script" 2>&1) || true
  if [ "$got" = "$want" ]; then
    echo "ok   $name"
  else
    echo "FAIL $name: want '$want', got '$got'"
    failures=$((failures + 1))
  fi
}

expect_current() {
  local name=$1 want=$2 got
  got=$("$script" --current)
  if [ "$got" = "$want" ]; then
    echo "ok   $name"
  else
    echo "FAIL $name: want '$want', got '$got'"
    failures=$((failures + 1))
  fi
}

new_repo; commit "feat: first"; expect "no tags, feat" 0.1.0
new_repo; commit "fix: first"; expect "no tags, fix only" 0.0.1
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "fix: b"; expect "fix after v1.2.3" 1.2.4
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "feat(x): b"; expect "feat with scope" 1.3.0
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "feat!: b"; expect "feat!" 2.0.0
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "refactor(core)!: b"; expect "scoped breaking" 2.0.0
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "$(printf 'fix: b\n\nBREAKING CHANGE: gone')"; expect "BREAKING CHANGE footer" 2.0.0
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "$(printf 'fix: b\n\nBREAKING-CHANGE: gone')"; expect "BREAKING-CHANGE footer" 2.0.0
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "build(deps): Bump x from 1 to 2 (#9)"; expect "dependabot" 1.2.4
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "Update readme"; expect "non-conventional" 1.2.4
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "fix: b"; commit "feat: c"; commit "docs: d"; expect "mixed takes highest (minor)" 1.3.0
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "feat: b"; commit "feat!: c"; commit "fix: d"; expect "mixed takes highest (major)" 2.0.0
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "feat: b"; git tag -a v1.3.0 -m r; expect "HEAD already tagged" 1.3.0
new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "fix: b"; git tag -a nightly -m r; git tag -a v1.9 -m r; git tag -a v2.0.0-rc1 -m r; expect "non-semver tags ignored" 1.2.4
new_repo; commit "fix: a"; git tag -a v1.2.9 -m r; git tag -a v1.2.10 -m r; commit "fix: b"; expect "version sort" 1.2.11

new_repo; commit "fix: a"; git tag -a v1.2.3 -m r; commit "fix: b"
expect_current "--current" 1.2.3
new_repo; commit "fix: a"
expect_current "--current without tags" 0.0.0

new_repo; commit "fix: a"; commit "feat: b"
git clone -q --depth 1 "file://$work/repo" "$work/shallow"
cd "$work/shallow"
if out=$("$script" 2>&1); then
  echo "FAIL shallow clone: expected an error, got '$out'"; failures=$((failures + 1))
else
  echo "ok   shallow clone fails"
fi

[ "$failures" -eq 0 ] || { echo "$failures failure(s)"; exit 1; }
