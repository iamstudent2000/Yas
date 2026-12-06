# YasPortal

Blazor Server intranet for organization, positions, permissions, and approval workflows. .NET 10, EF Core, SQL Server.

Persian RTL UI. Authority is tied to **positions**, not to people: whoever currently holds a position may act for it.

## Run

SQL Server Express locally. Connection string in `src/YasPortal.Web/appsettings.json`:

```
Server=.\SQLEXPRESS;Database=YasPortalClean;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true
```

```bash
dotnet run --project src/YasPortal.Web
```

Development creates the schema with `EnsureCreated` and runs `DevelopmentDataSeeder`. There is no migration workflow. Drop `YasPortalClean` and restart whenever the schema needs a clean slate. The seeder also deletes and recreates the database if required columns are missing.

## Authentication

Cookie auth (`YasPortal.Auth`, 8 hours, sliding). Passwords are hashed on `Employee`. Login is `POST /account/login`. Logout is `POST /account/logout`. A non-admin cannot sign in without an active position assignment.

Development seed accounts (created on first run):

| Username | Password | Admin | Position |
|---|---|---|---|
| `admin` | `Admin123!` | Yes | none — admin track |
| `employee` | `Employee123!` | No | کارمند |
| `manager` | `Manager123!` | No | مدیر واحد |
| `hr` | `Hr123!` | No | مدیر منابع انسانی |
| `finance` | `Finance123!` | No | کارشناس مالی |

Seeded position tree:

```
مدیر سامانه
├─ مدیر منابع انسانی   (hr)
└─ مدیر واحد             (manager)
    ├─ کارشناس مالی         (finance)
    └─ کارمند               (employee)
```

## Authorization model

No Identity roles. No SuperAdmin bypass. `Employee.IsAdmin` only selects which grant tables are snapshotted.

Two independent grant tracks, evaluated when the cookie is written (login or `POST /account/position`):

- **Admin track** (`Employee.IsAdmin == true`): `EmployeePermission` + `EmployeePermissionGroup`. No active position. Admins do not receive position grants.
- **Employee track** (`Employee.IsAdmin == false`): `UserPositionPermission` + `UserPositionPermissionGroup` for the **currently selected** active position only. Switching position rebuilds the cookie so the previous position's grants cannot leak.

`PermissionChecker` then reads only the snapshot in the cookie — repeated `yas_permission` claims. It does not hit the database.

Cookie claims:

| Claim | Meaning |
|---|---|
| `NameIdentifier` | Employee id |
| `Name` | Username |
| `yas_is_admin` | `Employee.IsAdmin` at sign-in |
| `yas_active_position_id` | Selected position (non-admin) |
| `yas_permission` | One claim per granted permission code |

Grant or revoke changes reach the cookie within about 2 minutes (the cookie is re-checked against the database and refreshed; a deactivated person is signed out at that check), or at the next login or position switch. Workflow **actions** are an exception: inbox load and step decisions re-check that the actor still holds the claimed position (`WorkflowService.HoldsActivePositionAsync`); every decision (single or bulk) is saved by `WorkflowService.DecideAsync`, which also refuses a request that changed after the approver's page loaded (the page sends the `Revision` it showed).

## Workflow / requests

Employees submit fixed-type requests that route through the org hierarchy.

- **Types and fields are fixed in code** (`WorkflowFieldCatalog`): Leave, Purchase, Access, Loan, Helpdesk, Work Report. Not admin-editable.
- **Approval steps are admin-editable** (`WorkflowStepDefinition`, `/admin/workflows`, `Admin.Workflows`). Each step is either *N levels up* the requester's position tree, or a fixed position. The seeder writes a default path per type only if that type has no steps yet — later admin edits are never overwritten.
- A step's actor is *whoever currently holds* the resolved position, not a person snapshotted at submit time.
- Submit resolves the path then. Resubmit (after return-to-requester) starts a **new round** with a freshly resolved path; the closed round is kept as history (`Superseded` for unused pending steps).
- Requester can cancel only while returned, or while pending with no approval yet in the current round.
- `RequesterHasSeenLatestUpdate` drives the "my requests" badge.

Default seed paths:

| Type | Path |
|---|---|
| Leave | direct manager → HR |
| Purchase | direct manager → finance |
| Access | direct manager → مدیر سامانه |
| Loan | direct manager → finance → HR |
| Helpdesk | مدیر سامانه (fills part 2, the support action, before approving) |
| Work Report | direct manager |

Pages: the request pages are `/requests/new`, `/requests/mine`, `/requests/inbox`, `/requests/team`, `/requests/new-for-team` and the admin pages `/admin/requests`, `/admin/workflows`. Actions in the inbox are gated by the Approve / Reject / ReturnToRequester / ReturnToPreviousStep permissions.

Helpdesk specifics: part 1 has category, priority, affected system, location and contact phone besides subject and description; part 2 (شرح اقدام انجام‌شده, time spent) is filled by the handler's step, so approving means "resolved". Pending helpdesk requests show a badge with the priority and how long they have been waiting (`HelpdeskWaiting`: time since the current round was submitted; no target times). Requesters can attach up to 3 files (5 MB each) at submission, on every request type made from the request forms (not store orders) (`WorkflowRequestAttachment`, downloads at `/requests/files/{id}` only for people who may see the request).

A manager-level step with nobody that far up the tree clamps to the highest ancestor that exists, or is skipped if the requester has no manager at all.

## Organization rules

Enforced in domain + persistence, not only in UI:

- Inactive employee cannot hold an active assignment. Deactivate ends all assignments and clears last-position preference.
- A position has at most one active employee (filtered unique index on `EmployeePositions`).
- Position hierarchy cycles are rejected before save.
- Assignment history opens on create/reactivate and closes when the assignment ends.
- Employee, Organization, Position, and PermissionGroup have a manually entered `Code`.

## Pages

Every page names its permission in the `@attribute [Authorize(...)]` line at the top of its `.razor` file; the permission codes are in `PermissionCatalog`, and the sidebar and section tabs are built from `src/YasPortal.Web/Services/SectionNav.cs`. Public pages (open without signing in): home, gallery, guides, phone book.

## Solution

- `src/YasPortal.Domain` — entities and invariants
- `src/YasPortal.Application` — contracts (`ICurrentUser`, `IPermissionChecker`, permission policies)
- `src/YasPortal.Infrastructure` — EF Core, permission snapshot, authorization handler, seeder, and the services with the business rules (`WorkflowService`, `NotificationService`, `StoreService`, `StoreOrderService`, `StoreLotteryService`, `PersianText`)
- `src/YasPortal.Web` — Blazor Server UI, cookie endpoints, page helper services (exports, PDF, display helpers)
- `tests/YasPortal.Tests` — tests
