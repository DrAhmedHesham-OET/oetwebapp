using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OetLearner.Api.Data;

#nullable disable

namespace OetLearner.Api.Data.Migrations;

/// <summary>
/// "Compound Words" list for Listening Recalls (owner brief 30 Nov 2026). Adds the per-word flag and ticks the words
/// found by reading the live bank on 1 Dec 2026: two everyday English words written as one (neoclassical medical
/// terms and prefix or suffix forms are not listed). No word, frequency, set or access changes. Admins tick or untick
/// any word afterwards. "UpdatedAt" is deliberately untouched: learners see it as the date the word last repeated.
/// </summary>
[DbContext(typeof(LearnerDbContext))]
[Migration("20270319090000_RecallCompoundWords")]
public partial class RecallCompoundWords : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsCompoundWord",
            table: "VocabularyTerms",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.Sql("""
UPDATE "VocabularyTerms" SET "IsCompoundWord" = TRUE
WHERE "Status" <> 'archived'
  AND "RecallSetCodesJson" NOT IN ('', '[]')
  AND lower("Term") IN (
    'backache', 'bartender', 'basketball', 'beeswax', 'bloodshot', 'breadwinner', 'breastfeed', 'breastfeeding',
    'chickenpox', 'chickpeas', 'collarbone', 'dressmaker', 'dressmaking', 'earache', 'earaches', 'eyebrows',
    'eyelashes', 'eyelid', 'eyelids', 'eyesight', 'fingertips', 'firefighter', 'footwear', 'freelancer',
    'gallbladder', 'gallstone', 'gallstones', 'grandmother', 'hairdresser', 'hamstring', 'handwashing', 'handwriting',
    'headache', 'headaches', 'heartbeat', 'heartburn', 'housebound', 'housework', 'insoles', 'jellyfish', 'keyboard',
    'layout', 'lifeguard', 'lifestyle', 'marshmallow', 'midwife', 'mouthwash', 'nightmares', 'nosebleed', 'nosebleeds',
    'outset', 'overlooked', 'pacemaker', 'painkiller', 'painkillers', 'peppermint', 'poliovirus', 'ribcage',
    'salesperson', 'seafood', 'shellfish', 'shinbone', 'shoestrings', 'toothbrush', 'toothpick', 'warehouse',
    'weightlifting', 'whiplash', 'withdrawn');
""");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
        => migrationBuilder.DropColumn(name: "IsCompoundWord", table: "VocabularyTerms");
}
