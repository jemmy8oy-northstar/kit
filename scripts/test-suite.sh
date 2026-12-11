#!/usr/bin/env bash
# Kit's whole test suite as one command: every step .github/workflows/ci.yml runs, in the same order
# (TestDirectiveTests pins that). It is the command a "# kit:test" line in kit.beh would name
# (BEH-ORCH-18 slice 2), so that a test run of a Kit pull request needs no model call.
#
# claude-code-bot#151, 2026-12-02: the haiku test agent judged 9d213915 and 7386d0a red, and this
# suite passed on both. The runner image has no ICU: without it .NET starts only with globalisation
# invariant, and then exactly two ReportConformanceTests fail, because they are about ICU collation.
# So where ICU is missing this script runs invariant and leaves out those two tests BY NAME, and says
# so. Every other test still decides the verdict; CI on the promotion to main runs all of them with
# ICU. Once the runner image carries ICU, the exclusion stops applying by itself.
#
# The runner image has no .NET SDK either, so the script fetches one when none is on PATH. Everything
# it downloads goes under the checkout's parent (the runner's /work scratch, 3Gi), never $HOME, which
# is a 512Mi emptyDir there.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
scratch="${KIT_TEST_SCRATCH:-$(dirname "$root")/.kit-test}"
mkdir -p "$scratch"

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export NUGET_PACKAGES="${NUGET_PACKAGES:-$scratch/nuget}"
export npm_config_cache="${npm_config_cache:-$scratch/npm}"

# The tests that need ICU, left out only where there is none (see above).
icu_only='FullyQualifiedName!~ReportConformanceTests.Globalization_is_ICU_so_locale_order_is_reachable&FullyQualifiedName!~ReportConformanceTests.Report_reproduces_Node_on_the_branches_the_goldens_miss'
test_filter=()
if compgen -G '/usr/lib/*/libicuuc.so*' > /dev/null || compgen -G '/usr/lib/libicuuc.so*' > /dev/null; then
  unset DOTNET_SYSTEM_GLOBALIZATION_INVARIANT
else
  echo "test-suite: NOTE no ICU here, so globalisation is invariant and the 2 ICU collation tests are left out"
  export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
  test_filter=(--filter "$icu_only")
fi

if ! command -v dotnet > /dev/null 2>&1 || ! dotnet --list-sdks 2> /dev/null | grep -q '^10\.'; then
  echo "test-suite: no .NET 10 SDK on PATH; installing one into $scratch/dotnet"
  curl -fsSL --retry 3 https://dot.net/v1/dotnet-install.sh -o "$scratch/dotnet-install.sh"
  bash "$scratch/dotnet-install.sh" --channel 10.0 --install-dir "$scratch/dotnet" --no-path
  export DOTNET_ROOT="$scratch/dotnet"
  export PATH="$DOTNET_ROOT:$PATH"
fi

# The runner image has no kill binary (no procps), and a test that starts one fails only there: the first two scripted
# runs were red on exactly that (claude-code-bot#151). Branches older than the fix still carry such a test, so give
# them bash's own kill as a binary.
if ! type -P kill > /dev/null; then
  mkdir -p "$scratch/bin"
  printf '#!/usr/bin/env bash\nkill "$@"\n' > "$scratch/bin/kill"
  chmod +x "$scratch/bin/kill"
  export PATH="$scratch/bin:$PATH"
fi

cd "$root"
echo "test-suite: backend"
dotnet restore ./backend
# No build servers: they would outlive the build and hold memory through the tests (the runner has 2Gi).
dotnet build ./backend --no-restore --configuration Release --disable-build-servers
dotnet test ./backend --no-build --configuration Release --verbosity normal "${test_filter[@]}"
# ci.yml's gate step, as it is (kit#919): one check on the .kit/features tree once it exists, else the flat two.
kit_check() {
  dotnet run --project backend/Balenthiran.Kit.Cli \
    --no-build --configuration Release -- check "$@"
}
# No pipe: Actions runs bash with pipefail, and `find | grep -q` can
# fail on SIGPIPE even when a file is found.
if [ -n "$(find .kit/features -name '*.kit' -print -quit 2>/dev/null)" ]; then
  kit_check kit --repo . --dir .kit
else
  kit_check kit --repo . --dir prototypes/behaviour-ast/behaviours
  kit_check kit-ui --repo . --dir prototypes/behaviour-ast/behaviours
fi

echo "test-suite: ui"
cd "$root/prototypes/behaviour-ast/ui"
npm ci
npm run lint
npm run build
npm test
echo "test-suite: passed"
