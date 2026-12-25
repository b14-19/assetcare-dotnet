# Interview walkthrough

This is an AI-assisted original practice project. Run it yourself, inspect the code, and be ready to explain changes you make before listing it as a completed personal project.

**1-minute pitch:** AssetCare models equipment maintenance for a fictional factory. The overview summarizes operational equipment, active work and overdue tickets. The ASP.NET Core API separates storage/business rules from HTTP routing. Orders cannot skip states, completed orders are protected, and assets with related orders cannot be deleted. A responsive browser dashboard calls the API. Local JSON persistence makes the demo easy to reproduce without infrastructure.

### Questions worth preparing
- Why use HTTP 409 for duplicate codes and invalid state transitions rather than 400?
- How does the lock plus temporary-file replacement avoid lost updates in one process? What changes for multiple replicas?
- How would you model Asset and WorkOrder with EF Core foreign keys, a unique index, transactions, and migration support?
- How would you add authenticated operator and supervisor roles? Where should authorization decisions live?
- How does the frontend render untrusted text safely? Why avoid HTML string interpolation?
- How would you verify stale concurrent transitions using an ETag or row-version field?

### Suggested practical extension
Replace file storage with EF Core and SQLite/PostgreSQL; keep the API contract, add migrations, introduce an audit-event entity and test a failed concurrent transition. This is a useful way to demonstrate your own comprehension and contribution.
