// [PORT-TODO: BookstoreDbInitializer was removed per migration instructions.
// The EF6 DropCreateDatabaseIfModelChanges<T> initializer pattern does not exist in EF Core.
// Seed data (ReferenceDataItems, Books) should be moved to ApplicationDbContext.OnModelCreating
// using modelBuilder.Entity<T>().HasData(...) if seeding is still required,
// or use EF Core migrations to seed data.]

namespace Bookstore.Data
{
    // This class is intentionally empty. The EF6 database initializer has been removed
    // as part of the migration to EF Core. See the PORT-TODO above for seed data guidance.
}
