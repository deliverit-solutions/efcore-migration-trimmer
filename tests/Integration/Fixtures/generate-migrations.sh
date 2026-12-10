#!/usr/bin/env bash
# Regenerates the fixture migration histories with `dotnet ef`, one migration per model step.
# Run from anywhere; needs the dotnet-ef local tool (dotnet tool restore).
# Generated files are committed unchanged, except the Sql() call patched into Step08 and the
# DropSchema call patched into Step22.
set -euo pipefail
cd "$(dirname "$0")"

LATEST=$(grep -oE 'LatestStep = [0-9]+' Shared/ShopModel.cs | grep -oE '[0-9]+')

# Step22 moves the only object out of the "billing" schema. EF Core never emits DropSchema
# (dotnet/efcore release/11.0, src/EFCore.Relational/Migrations/Internal/MigrationsModelDiffer.cs:
# MigrationsModelDiffer.Remove(string) returns no operations), so the end of Up() drops it by hand;
# Down() already has the EnsureSchema that EF Core generates.
patch_drop_schema() {
  local file
  file=$(ls "$1"/Migrations/*_Step22.cs | grep -v Designer)
  perl -0pi -e 's/\n( *)\}(\n\n *\/\/\/ <inheritdoc \/>\n *protected override void Down)/\n\n$1    migrationBuilder.DropSchema(\n$1        name: "billing");\n$1}$2/' "$file"
  grep -q 'DropSchema' "$file"
}

generate() {
  local project=$1 startup=$2
  rm -rf "$project/Migrations"
  dotnet build "$startup" -v:q -nologo >/dev/null
  for step in $(seq 1 "$LATEST"); do
    local name
    name=$(printf 'Step%02d' "$step")
    FIXTURE_STEP=$step dotnet ef migrations add "$name" --project "$project" --startup-project "$startup" \
      --context ShopContext --output-dir Migrations >/dev/null
    if [ "$step" -eq 8 ]; then
      local file
      file=$(ls "$project"/Migrations/*_Step08.cs | grep -v Designer)
      # Hand-written SQL in Up and Down: the trimmer must keep such migrations byte-identical too.
      perl -0pi -e 's/(protected override void Up\(MigrationBuilder migrationBuilder\)\s*\{)/$1\n            migrationBuilder.Sql("SELECT 1;");/; s/(protected override void Down\(MigrationBuilder migrationBuilder\)\s*\{)/$1\n            migrationBuilder.Sql("SELECT 2;");/' "$file"
    fi
    if [ "$step" -eq 22 ] && [ "$project" != Shop.Sqlite.Data ]; then
      patch_drop_schema "$project"
    fi
    sleep 1 # migration ids are timestamps with one-second resolution
  done
}

generate Shop.Sqlite.Data Shop.Sqlite.App
generate Shop.SqlServer Shop.SqlServer
generate Shop.Npgsql Shop.Npgsql
echo "Generated $LATEST migrations per provider."
