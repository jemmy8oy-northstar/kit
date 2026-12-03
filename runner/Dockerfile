# syntax=docker/dockerfile:1

# BEH-USERS-9, slice B: the image one agent run starts from. A run is a short-lived
# Kubernetes Job (slice C) that clones the user's repo into scratch disk, lets Claude Code
# work headless, pushes, and exits. Nothing in this image is a secret: the run's env is.
#
# BEH-ORCH-7 slice 3: the pool loop and the claimer sidecar are C# programs, as Kit is
# (backend/Balenthiran.Kit.Pool, backend/Balenthiran.Kit.Claimer). They are built here, so the
# build context is the repo root, not runner/ (runner-image.yml says so).

# ── build the pool and the claimer ───────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Only what the two projects need: neither references another project, and both take the
# shared analyzer settings from backend/.
COPY backend/Directory.Build.props backend/.editorconfig backend/
COPY backend/Balenthiran.Kit.Pool/ backend/Balenthiran.Kit.Pool/
COPY backend/Balenthiran.Kit.Claimer/ backend/Balenthiran.Kit.Claimer/
RUN dotnet publish backend/Balenthiran.Kit.Pool/Balenthiran.Kit.Pool.csproj -c Release -o /out/pool \
 && dotnet publish backend/Balenthiran.Kit.Claimer/Balenthiran.Kit.Claimer.csproj -c Release -o /out/claimer

# The .NET runtime both programs run on, copied whole into the node image below.
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS dotnet

# ── the runner ───────────────────────────────────────────────────────────────
FROM node:22-bookworm-slim

ARG CLAUDE_CODE_VERSION=2.1.318

# libssl3 is what .NET's HttpClient uses for TLS (the claimer reaches Kit over https); it is
# named rather than left to arrive with curl.
RUN apt-get update \
 && apt-get install -y --no-install-recommends git curl ca-certificates libssl3 \
 && rm -rf /var/lib/apt/lists/* \
 && npm install -g "@anthropic-ai/claude-code@${CLAUDE_CODE_VERSION}" \
 && npm cache clean --force

# The pool and the claimer, owned by root so a run (the runner user) cannot change them.
# DOTNET_SYSTEM_GLOBALIZATION_INVARIANT: the image has no ICU, and neither program needs culture data.
# DOTNET_EnableDiagnostics=0: the claimer's root filesystem is read-only, so the runtime must
# not try to make its diagnostic pipes in /tmp.
COPY --from=dotnet /usr/share/dotnet /usr/share/dotnet
COPY --from=build /out/pool /opt/kit/pool
COPY --from=build /out/claimer /opt/kit/claimer
ENV DOTNET_ROOT=/usr/share/dotnet \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
# The same two commands helm/templates/runner.yaml already runs, so the chart does not change.
# The runner pool's loop (BEH-USERS-9): claims a queued run from Kit, runs kit-run, reports, repeats.
# The claimer sidecar (kit#701): the same image, run with `kit-claimer` as the command. It alone holds the pool
# token, so a run in the runner container has no token to read.
RUN ln -s /opt/kit/pool/Balenthiran.Kit.Pool /usr/local/bin/kit-pool \
 && ln -s /opt/kit/claimer/Balenthiran.Kit.Claimer /usr/local/bin/kit-claimer

# Not root, and a home that is scratch: the Job mounts an emptyDir over /work.
RUN useradd --create-home --uid 10001 --shell /bin/bash runner \
 && mkdir /work && chown runner:runner /work
USER runner
WORKDIR /work
ENV HOME=/home/runner

COPY --chown=runner:runner runner/entrypoint.sh /usr/local/bin/kit-run
RUN chmod 0555 /usr/local/bin/kit-run

ENTRYPOINT ["/usr/local/bin/kit-run"]
