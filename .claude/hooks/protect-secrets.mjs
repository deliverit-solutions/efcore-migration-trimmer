#!/usr/bin/env node
// PreToolUse hook: blocks Claude from reading or modifying secret files (.env*, .dev.vars*)
// and from printing secret env vars. Example files (*.example) stay accessible.
// Skill scripts read the key themselves, so their commands never mention the secret file.
// Exit code 2 = block the tool call; stderr is shown to Claude.
// Adjust SECRET_NAME to the project's secret variable names.

let raw = '';
for await (const chunk of process.stdin) raw += chunk;

let input;
try {
  input = JSON.parse(raw);
} catch {
  process.exit(0);
}

const tool = input.tool_name ?? '';
const args = input.tool_input ?? {};

// .env, .env.local, .env.production, .dev.vars, .dev.vars.prod … but not *.example
const SECRET_FILE = /(^|[\s/'"=*(<])\.(env|dev\.vars)(\.(?!example\b)[\w.-]+)?(?![\w.-])/;
const SECRET_FILE_GLOB = /\.(env|dev\.vars)\*|\.env\{|\.dev\.vars\{/;
const SECRET_NAME = /\b([A-Z0-9_]*(API_KEY|SECRET|SECRET_KEY|API_TOKEN|PASSWORD|NUGET_API_KEY|CONNECTION_STRING))\b/;
const ENV_DUMP = /(^|[;&|]\s*)(printenv|env|export -p|set)\s*($|[;&|>])/;
const KEYCHAIN = /\bsecurity\s+find-(generic|internet)-password\b/;

function block(reason) {
  console.error(`Blocked by .claude/hooks/protect-secrets.mjs: ${reason}. Secrets are off-limits to Claude; ask the user if a key is missing.`);
  process.exit(2);
}

// Scripts that run outside the sandbox (sandbox.excludedCommands) may only be called as a bare command:
// no env-var prefixes (NODE_OPTIONS=--require …), no node flags, nothing chained. List them here.
const UNSANDBOXED_SCRIPTS = [];

if (tool === 'Bash') {
  const cmd = String(args.command ?? '');
  if (/\bNODE_OPTIONS\b|\bNODE_PATH\b/.test(cmd)) block('command sets Node loader options');
  for (const script of UNSANDBOXED_SCRIPTS) {
    if (!cmd.includes(script)) continue;
    // Whole command must be a single plain invocation: no chaining, redirects, substitutions or expansions.
    if (!cmd.trim().startsWith(`node ${script} `) || /[;&|`$<>(){}\\\n\r]/.test(cmd)) {
      block(`${script} must be invoked exactly as "node ${script} <args>" with no shell metacharacters`);
    }
  }
  if (SECRET_FILE.test(cmd) || SECRET_FILE_GLOB.test(cmd)) block('command references a secret file');
  if (SECRET_NAME.test(cmd)) block('command references a secret variable');
  if (ENV_DUMP.test(cmd)) block('command dumps the environment');
  if (KEYCHAIN.test(cmd)) block('command reads the keychain');
} else {
  const targets = [args.file_path, args.path, args.pattern, args.glob, args.notebook_path]
    .filter(Boolean)
    .map(String);
  for (const t of targets) {
    const base = t.split('/').pop() ?? '';
    if (/^\.(env|dev\.vars)(\..+)?$/.test(base) && !base.endsWith('.example')) block(`${tool} on a secret file`);
    if (SECRET_FILE_GLOB.test(t)) block(`${tool} with a glob matching secret files`);
  }
}

process.exit(0);
