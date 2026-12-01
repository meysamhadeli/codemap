# Simple Patch Script Generator Skill

## Overview

This skill generates simple bash patch scripts using `cat` commands for creating, editing, and deleting files. The scripts are minimal, straightforward, and easy to review.

## When to Use This Skill

- Creating multiple files with content
- Updating existing files
- Deleting obsolete files
- Project scaffolding
- Applying configuration changes

## Rules

- Output only the bash script. Do not wrap it in a markdown fence and do not add prose.
- Start with `#!/usr/bin/env bash` and then `set -euo pipefail`.
- Use relative paths only. Do not use absolute paths such as `/home/...` or `C:\...`.
- Quote every path with single quotes, for example `'src/Example.cs'`.
- Write files with `cat > 'path' << 'CODEMAP_EOF'` and append with `cat >> 'path' << 'CODEMAP_EOF'`. Always use the `CODEMAP_EOF` delimiter.
- Delete files with `rm -f 'path'` and directories with `rm -rf 'path'`.
- Change only the files the task requires. Do not modify unrelated files.
- Run the narrowest relevant validation command last when the task asks for it.

## Script Template

```
#!/usr/bin/env bash
set -euo pipefail

echo "Applying patch..."

# Create or overwrite a file
mkdir -p 'src/Configurations'
cat > 'src/Configurations/BusinessConfiguration.cs' << 'CODEMAP_EOF'
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace App.Catalogs.Data.EntityConfigurations;

public class BusinessConfiguration : IEntityTypeConfiguration<Business>
{
    public void Configure(EntityTypeBuilder<Business> builder)
    {
        builder.ToTable("BUSINESS");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("ID").ValueGeneratedNever();
    }
}
CODEMAP_EOF

CODEMAP_EOF

# Append to an existing file
cat >> 'src/Program.cs' << 'CODEMAP_EOF'

// Add new services
builder.Services.AddScoped<IOfferService, OfferService>();
CODEMAP_EOF

# Delete files and directories
rm -f 'src/Old/ObsoleteConfig.cs'
rm -rf 'src/ObsoleteFolder'

# Validate
dotnet test tests/Tests.csproj --filter "FullyQualifiedName~BusinessConfiguration"

echo "Patch applied."
```