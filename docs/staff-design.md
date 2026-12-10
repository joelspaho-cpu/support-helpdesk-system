# Staff Side Design

## Overview
The staff side is the team behind customer operations. This is used by actual staff members.

## Scope
**V1 (building now):** category table with routing and default priority; staff accounts on ASP.NET Core Identity; staff login; a role-based landing page; an advisor ticket list ("My tickets") with a "Take next ticket" button and a ticket-number lookup; a ticket viewer (conversation and internal notes) shared by advisors and Managers; reply; internal note; escalate L1 to L2 with a required note; status transitions (resolve, and close by the assigned advisor with a required note); staff TOTP, built last so the core workflow can be tested with password-only login.

**Second pass:** work statuses, closing tickets automatically 5 days after Resolved, auto-assignment and the ticket pool, deadline-ordered queues, Manager UI for staff accounts, engineering referral, file uploads, SignalR, ticket history.

**Third pass:** Admin tools, Admin-defined roles with permissions, category tree and management UI, engineer & customer surveys, linked tickets, KPI dashboard, disposable-email blocking.

Sections below marked *(second pass)* describe the target design, not what is built.

## Roles and permissions
| Role | Created by | Scope |
|------|------------|--------|
| Admin | (seeded) | Create Manager accounts, overview the entire system, turn off/on services on demand, review logs, performance monitoring |
| Manager | Admin | Create Staff Accounts, reassign tickets, deactivate staff accounts, change staff role - not a customer facing role|
| Advisor L1 | Manager | Respond to tickets, escalate to another level, leave internal notes, review internal articles, access templates, review internal notes, change work statuses, sign out, sign in, review active tickets, change the logging of a case|
| Advisor L2 | Manager | everything in L1 + escalate to engineering + certain tickets that are otherwise not handled by L1 |
| Engineer | Manager | Review incoming escalations, respond - not a customer facing role|

L1 and L2 are separate tiers to the outside, but internally they are one `Advisor` role carrying a `Level`, since the distinction is scope rather than job function.

Roles are stored in Identity's role tables rather than an enum column, and `Level` stays a column on the staff account. In V1 every staff member holds exactly one role, and only Advisors carry a `Level`. The database cannot enforce either rule once roles live in a separate table, so both are enforced by the staff service. In V1 roles are only assigned when an account is created, and the create method checks both rules before saving. When role changes arrive with the Manager UI *(second pass)*, they go through a single role-change method that enforces the same rules and also rotates the security stamp, so the old cookie stops working. Role names are referenced through constants rather than string literals.

Pages are protected by policies named after what they allow (for example `CanEscalateToEngineering`) rather than by role names. In V1 each policy checks role and level.

*(Third pass)* An Admin creates job roles and ticks the permissions each one grants, stored as role claims. Only the policy definitions change to check those permissions, not the pages, and the `Level` rule becomes "the role grants working tickets at a level" rather than "is an Advisor".

How staff accounts are created :
=> Managers create staff accounts, they only specify the details such as their email (which should be a corporate email but for demo purposes this is TBD), full legal name, job role and the tools to customize their experience such as a signature or the interface

The Admin sits at the top of the creation chain and nothing can create it, so the seeder creates it at startup from configuration, along with the four roles. It runs on every startup and only creates what is missing. It creates accounts through the staff service rather than inserting rows, so the same rules apply as for any other account. A missing setting stops startup with the name of the setting.

Demo accounts (a Manager and an L1 and an L2 advisor) are created only when the `Seed:DemoData` setting is on, so a real deployment never contains accounts with shared passwords. There is no demo customer: customers register themselves, so the demo advisor dashboard starts empty until someone raises a ticket (see Open questions).

In V1 the Manager UI does not exist yet, so the seeder is the only way staff accounts are created.

Staff accounts and user accounts are deactivated, never deleted *(second pass)*. A staff member's messages, assignments and history rows all reference their account, so deleting it would either be blocked by the foreign keys or erase the audit trail.

## Staff authentication
Staff accounts use ASP.NET Core Identity, registered with `AddIdentityCore` so the customer cookie stays the app's default scheme. `Staff` inherits from Identity's user class, so login fields (email, password hash, security stamp, lockout) and staff fields (display name, level, signature) share one table.

Staff two-factor authentication uses authenticator apps (TOTP) rather than emailed codes.

The security stamp is re-validated on every staff request, so banning a staff member or changing their role takes effect immediately. Each check loads the staff row and rebuilds the cookie's claims, a few small queries; staff are few and staff pages already query the database, so the cost is negligible. Customer sessions are re-validated on a longer interval.

Rotating the stamp signs a staff member out on every device at once. Signing out one specific device remotely (a lost phone, or a Manager ending one of an agent's sessions) is not possible with this design; see Decisions and alternatives.

*(Second pass)* A SignalR connection is authenticated once when it opens and is not re-checked afterwards, so a ban must also close the staff member's open connections.

## Landing pages
After signing in, staff are sent to `/StaffView/Home`, a page that renders nothing. It checks the staff member's role and redirects: Advisors to "My tickets" (the advisor dashboard), Managers, Admins and Engineers to a temporary work-in-progress page until their own pages exist, and anyone with no role to Access Denied. The site logo and the footer link also point to Home, so the rule for where each role lands lives in one place. A local return URL (a staff page the person was trying to open before signing in) takes priority over Home.

The advisor pages sit in their own folder protected by an advisor-only policy. Managers will get a separate read-only page listing all tickets, rather than access to the advisor folder. The single-ticket viewer is the exception: it lives in its own folder that both roles can open (see Ticket viewer).

## Ticket viewer
One page shows a ticket by its number: subject, status, priority, level, category, customer and assignee, then the conversation (the customer's request, customer replies and advisor replies) in the main column, and internal notes in a separate side column so a note is never mistaken for something the customer can see. The assigned advisor can reply from the viewer, and staff involved with the ticket can add notes (see Ticket statuses).

The viewer is in its own folder under a policy named after the capability, `CanViewTickets`, which in V1 admits Advisors and Managers. Admins and Engineers are refused.

Viewing is deliberately lenient: any advisor or Manager can open any ticket by number, not only tickets assigned to them. Customers quote old ticket numbers, the planned archive lists tickets an advisor has worked on but no longer owns, and Managers monitor tickets they never handle. This is the intended rule rather than a missing ownership check. What staff can *change* is decided separately, in the service, by who owns the ticket or has written on it; hiding a button is never the check.

The page reads a view model built by one database query rather than the ticket entity, so only the fields it displays leave the database; the customer's IP address and the staff and customer account rows are never loaded.

"My tickets" has a ticket-number box. It submits to "My tickets" itself rather than to the viewer: a known number redirects to the viewer, and an unknown one shows an error under the box with the number still in it, alongside the advisor's ticket list. A viewer address with an unknown number (typed by hand) sends the person to Home with a message, so each role lands on its own page. After "Take next ticket" succeeds, the advisor lands on the viewer for the ticket they just took.

## Availability *(second pass)*
When first logged in, the status sits on Idle and has to be switched to a relevant status straight away depending on advisor scheduling.

Statuses are :
Available - work status
Training - transition training, newhires sit on this status, not a work status
Break - scheduled breaks in accordance with business rules, not a work status
Lunch - scheduled lunch in accordance with business rules, not a work status
Offline - when a case needs further research and followup before a reply, not a work status

## Ticket categories
Categories live in their own table rather than an enum, so the routing rules are data instead of a `switch` in code.

A row carries the level that handles that question (`HandledByLevel`) and the priority tickets default to (`DefaultPriority`), which the advisor can adjust on triage.

Parent/child subcategories are third pass: a row holds a parent ID, and a null parent means the row is itself a parent.

## Assignment *(second pass)*
A database query looks at all available advisors and renders them by whoever has the least and assigns constantly until theres unavailable advisors at that point the tickets sit on a ticket pool to wait until an advisor is available to take more tickets. If a ticket is closed it moves out of the advisor queue, if the user decides to reply it gets pushed back into that advisors queue depending on severity.

In V1 there is no assignment engine. Instead of browsing a list and claiming a ticket, the advisor presses "Take next ticket" and the server assigns them the next waiting ticket at their level: highest priority first, then oldest. Advisors cannot cherry-pick easy tickets, and nothing needs to track who is online. Auto-assignment later sets the same `AssignedToStaffID` column, so nothing built now is thrown away.

A ticket can be taken when it is at the advisor's level, nobody is assigned to it, and its status is Open or AwaitingInteraction. The status check is an allowlist, so a status added later is excluded until someone decides it should be takeable.

Two advisors pressing the button at the same moment must not both get the same ticket. The server first reads the top ticket's ID, then assigns it with a single `UPDATE` whose `WHERE` repeats every takeable condition plus that ID. If another advisor got there first, the update matches no rows and the server tries the next ticket, up to five times. The database applies one `UPDATE` to a row atomically, so exactly one advisor wins.

"My tickets" lists the advisor's Open and AwaitingInteraction tickets, Open first (those are waiting on the advisor), then by priority and age. A ticket the advisor holds in AwaitingInteraction stays assigned to them and returns to Open when the customer replies. A ticket also stays assigned through Resolved and Closed (see Ticket statuses).

Assigning a ticket does not change `UpdatedAt`. `UpdatedAt` means "someone last worked on this case", and the customer sees it as "Last updated". It changes on replies, on customer-visible status changes, and on internal notes while the ticket is not Closed, so a customer can tell their case is still being looked at even when there is nothing new to read. Because notes change it, it must not be used to order the advisor's queue.

*(Planned, after status transitions)* A handled-tickets archive with pagination lists the tickets an advisor owns or has written a message on, including tickets they escalated (the escalation note is a message). Search comes later.

## Queue and deadlines *(second pass)*
Mission Critical - response within 4 hours
High - response in 1 business day
Standard - response in 2 business days
Low - response in 3 days

Deadlines are stored on the ticket rather than computed, so they survive transfers and changes to the SLA rules. `DueAt` is set at creation from the priority, and on escalation the elapsed wait time carries over rather than the clock restarting.

Tickets are ordered by the values above, and one approaching its deadline moves to the top of the queue. Assignment itself is sticky - the advisor's view re-sorts, the ticket is not reassigned.

## Escalation
The assigned advisor can escalate a ticket that is Open or AwaitingInteraction to any higher level, and must give a reason. Staff see the levels as departments ("EMEA Level 1", "EMEA Level 2"); the names are display only, and the code and database keep the `Level` enum.

Escalating raises the ticket's level, clears the assignment and changes `UpdatedAt`, and the reason is saved as an internal note of type Escalation (shown in a different colour) in the same transaction. The status is retained; the ticket waits in the pool until an advisor at the new level takes it. Because "Take next ticket" accepts both Open and AwaitingInteraction, an escalated ticket that is waiting on the customer can still be taken. The advisor stays on the ticket's page afterwards: they can no longer reply, but they can still add notes, because the escalation note makes them an author on the ticket.

The rule is enforced by one conditional `UPDATE` (assigned to this advisor, allowed status, ticket level below the target), so a repeated submit matches no row and is refused. The viewer shows the form from a `CanEscalate` flag computed from the same rule; at the highest level the button is shown disabled.

Escalation only goes upwards: advisors cannot move a ticket to their own level or a lower one. A senior advisor is already briefed on the case, so passing it back down wastes that. Exceptional moves (for example, an advisor leaving) are a Manager reassignment *(second pass, Manager UI)*.

Engineering is not a level. Referring a ticket to engineering will be a separate request for technical assistance (RTA): the advisor fills in a template and it reaches an engineer, while the ticket stays where it is *(second pass)*.

Engineering referral *(second pass)*: engineers receive ticket escalations with the template in front of them, they will be able to review any attachments and respond to a separate conversation linked to that ticket. Engineering team is not related to the ticket any other way however

## Ticket statuses
Open — awaiting advisor action
AwaitingInteraction — advisor has replied, waiting on the customer
Resolved — advisor considers it handled (customer can still reply)
Closed — terminal (set by the customer, or by the assigned advisor with a required internal note; automatically 5 days after Resolved in the second pass)

| From | To | Who |
|------|-----|-----|
| Open | AwaitingInteraction | Advisor posts a reply |
| AwaitingInteraction | Open | Customer replies |
| AwaitingInteraction | Resolved | Assigned advisor |
| Resolved | Open | Customer replies (within the 5 day reopen window once auto-close exists) |
| Resolved | Closed | System, 5 days after Resolved *(second pass)* |
| Open / AwaitingInteraction / Resolved | Closed | Customer ends it |
| Open / AwaitingInteraction / Resolved | Closed | Assigned advisor, with a required internal note (for example, abuse) |

A customer can close a ticket at any point, including while it is still Open.

Only the assigned advisor can reply, and only while the ticket is Open or AwaitingInteraction (an allowlist); once the advisor has resolved a ticket, only the customer can reply. The customer can reply while the ticket is Open, AwaitingInteraction or Resolved, and any customer reply sets it back to Open. The viewer shows the reply box from a `CanReply` flag that the service computes from the same rule it enforces on save. The 5-day reopen window is not enforced yet: until auto-close exists, a customer reply reopens a Resolved ticket at any time. Both reply methods check the rule in the same conditional `UPDATE` that sets the new status, inside a transaction with the message insert. A reply that loses a race with a close, or with any other status change, is refused rather than reopening the ticket, and a refused reply leaves no message behind.

Only the assigned advisor can resolve a ticket, and only from AwaitingInteraction, which means the last public message is the advisor's. That reply should tell the customer they can still reply if the issue persists; this is a working rule for advisors, not something the system checks. The rule is a status check rather than a lookup of the last message's author: the two are equivalent because, today, only an advisor reply sets AwaitingInteraction and only a customer reply sets Open. Any new way of setting either status (for example a staff "reopen" action) breaks that equivalence, and this rule must be revisited. Resolving changes `UpdatedAt` and keeps the assignment, so a customer reply puts the ticket back in the same advisor's "My tickets". The viewer shows the "Mark as resolved" button to the assigned advisor while the ticket is Open or AwaitingInteraction, greyed out unless a `CanResolve` flag, computed from the same rule, is true. The rule itself is enforced by a single conditional `UPDATE`, so a customer reply that arrives first makes the resolve fail instead of being resolved over.

The assigned advisor, at either level, can close a ticket that should not continue, for example in cases of abuse. A close requires an internal note giving the reason. The note and the status change are saved together in one save, so a closed ticket is never left without its reason. Closing changes `UpdatedAt` and keeps the assignment. There is one `Closed` status for both customer and staff closes (renamed from `ClosedByUser`).

Closed is terminal. The reply box is hidden, and the server rejects any reply to a closed ticket regardless of what the client sends. Reopening uses the same ticket, not a new one.

Internal notes are not replies. A note can be added by the assigned advisor, by any staff member who has already written on the ticket (so an advisor who escalated it can still add context), or by a Manager. They never change the status, and they can be added to a Closed ticket (for example, a customer phones about a case that is already closed). A note changes `UpdatedAt` unless the ticket is Closed, where nothing is ongoing. In V1 a note is stored as a `Message` with `IsInternal` set, so every customer-facing message query must exclude internal messages.

## Ticket history *(second pass)*
Every action is recorded: when a reply is posted and by who, who escalated where, who placed an internal note, who uploaded what.

Replies and internal notes are already auditable because each is its own row, but escalations, assignments, status and priority changes mutate the ticket row and leave no trace. History writes will live inside the service methods alongside the change itself, so an action cannot be performed without being recorded.

Deferred from V1 to keep the core advisor workflow first. To keep it cheap to add, every ticket change in V1 already goes through a single service method, never through a page writing to the ticket directly, so adding history is one write per method.

Each row records its actor with an explicit `ActorType` (User, Staff or System, numbered from 1 so a forgotten value fails the check constraint) alongside nullable foreign keys to the user and the staff member. A check constraint ties them together: User rows carry only a user ID, Staff rows only a staff ID, and System rows neither.

## Decisions and alternatives
- Deadline based assignment is better but other alternatives featured a point based system which would have been difficult to adjust and prioritizing things based purely off of priority which wouldnt be good as less severe tickets sit waiting forever so the obvious choice is a mix of wait time and priority for assignment
- Websockets are the best solution to tracking stuff in real time, whether a response was made to a ticket the advisor is following up one, work status switch, whether a ticket was reassigned etc
- Categories are a table rather than an enum because routing and default priority are business rules that should be data a Manager can change, not a `switch` that needs a redeploy. The parent/child tree is deferred because a nullable self-referencing column is cheap to add later, whereas the foreign key on the ticket is expensive to retrofit once there are real tickets.
- Sessions are stateless: claims are signed into the cookie rather than held in a server-side store, so the app scales horizontally with no shared session store or sticky sessions. The cost is that a cookie cannot be revoked instantly, which matters because Managers ban accounts and change roles. This is handled with a security stamp, a value on the account, copied into the cookie at sign-in and re-checked periodically (on every request for staff), so rotating it invalidates every outstanding cookie at once and covers bans, role changes and password resets with one mechanism. Caching the stamps in process memory was considered and rejected: it would be per-instance, so a revoked session could survive on whichever instance had not seen the change, undoing the reason for choosing stateless cookies in the first place.
- Server-side sessions were considered for staff, since the stamp is checked on every staff request anyway. Sessions would add per-device remote sign-out and a list of active sessions, at the cost of a session table, a custom ticket store, a cleanup job for expired sessions and a database write per request if activity is tracked; role changes would still need the stored sessions updated. Instant revocation is the only V1 requirement and the stamp check provides it with one setting. If per-device sign-out is needed later, the cookie handler's `SessionStore` accepts a server-side store without changes to Identity, pages or authorization. Sessions were also ruled out for presence (who is actually online): a valid session does not mean the person is at their desk, whereas a SignalR connection drops when the tab closes.
- Reply-by-email was skipped in favour of a notification containing a link to the ticket. Inbound mail needs an unguessable per-ticket reply token because `From:` headers are trivially forged, plus quoted-text and signature stripping that never fully works. The link drives customers to the portal where ticket state is visible anyway.
- `AddIdentityCore` rather than `AddIdentity`: `AddIdentity` registers its own cookies as the app's default scheme, which would take over the customer login. `AddIdentityCore` adds only the requested services and leaves cookie configuration to the app.
- Staff login and staff data share one table (`Staff` inherits from Identity's user class). The alternative, a separate Identity account table linked one-to-one to a `Staff` profile, keeps credentials out of business data and would allow swapping the login provider (for example corporate single sign-on) without touching `Staff`. It costs two rows per staff member and an extra lookup at login, which is not worth it at this project's scale; it is the better fit for a larger system.
- The "only advisors have a Level" rule moved from a check constraint into the staff service, since a check constraint can only read its own row. A database trigger was considered: it would also catch direct SQL, but it hides the rule in the database and the SQLite test suite would never run it.
- Ticket history was moved to the second pass. Recovering history from before the table exists is impossible, but this project has only demo data, so deferring it loses nothing.
- Ticket IDs are sequential integers. Enumeration is already prevented by ownership being enforced in the query rather than by the URL being unguessable. At scale an opaque public identifier would be added alongside the integer key, to avoid leaking ticket volume, while keeping the integer for index performance.
- Staff sign-in uses ASP.NET Core Identity, while customer sign-in is built by hand. The customer side was built from scratch to learn how password hashing, lockout and verification codes work; Identity was chosen for staff because its built-in TOTP, security stamp, lockout and roles match the staff requirements. Customers and staff use separate cookie schemes, so a customer cookie can never open a staff page. Keeping two implementations of the same mechanics is a maintenance cost, since fixes and limits have to be kept aligned by hand. In production the customer side would move onto Identity too, and staff would likely sign in through corporate single sign-on.
- Staff roles live in Identity's role tables rather than a `StaffRole` enum, because a later version lets Admins create roles and grant permissions, which a fixed enum cannot model; switching later would have meant a data migration. The enum was simpler and type-safe. The cost lands in V1: the check constraint that limited `Level` to Advisors is dropped, and one role per account is no longer guaranteed by the schema. Both rules move into the staff service, as described under Roles and permissions. Identity's `AddToRoleAsync` does not rotate the security stamp, so the role-change method will rotate it explicitly.
- Staff 2FA uses authenticator apps (TOTP) through Identity's authenticator provider rather than emailed codes. The customer side already demonstrates emailed, stored and hashed codes; TOTP shows a different technique, needs no email delivery, and stores one shared secret per account rather than a code per login. Identity's email token provider was considered: it is less to build and could reuse the customer side's per-email resend limit, but it repeats the customer-side mechanism and depends on email delivery. The cost of TOTP is an enrolment page with a QR code, and demo access needs a plan (see Open questions).
- Creating a staff account and assigning its role run in one explicit transaction. Identity saves each step separately, so without it a failed role assignment would leave an account with no role, which the seeder would then skip on every later startup. The transaction covers both steps because the DbContext is scoped, so Identity's `UserManager` and the staff service share the same instance.
- The seeder checks for an Admin by role ("does any Admin exist?") rather than by the configured email. An email check would create a second Admin whenever the configured address changed. With the role check, the Admin's password only has to be configured until the first Admin exists and can then be removed from the server. Demo accounts are checked by email, because both advisors share the Advisor role.
- Staff passwords need at least 8 characters with mixed character types. NIST's guidance asks for 15 when a password is the only factor and 8 with multi-factor authentication. 8 is accepted because no staff account will be deployed before TOTP is mandatory; if demo accounts are ever exempted from TOTP, this needs revisiting.
- *(Second pass)* Ticket history stores an explicit `ActorType` plus two nullable foreign keys. A single `ActorID` column holding either a user or a staff ID was rejected because it cannot be a foreign key. Inferring System from both keys being null was rejected because a bug that forgets to set the actor would be recorded as a System action, silently and permanently corrupting the audit trail; with an explicit type, the check constraint rejects the row instead. `Message` keeps two foreign keys without a type because it has no System case, and its constraint already requires exactly one author.
- "Take next ticket" replaced manual claiming. Claiming from a list lets advisors cherry-pick easy tickets and leaves hard ones waiting; taking the next ticket removes that choice and needs no presence tracking.
- The race between two advisors taking the same ticket is handled by reading a candidate and then running a conditional `UPDATE` that re-checks every condition, retrying on a miss. Two alternatives were rejected. Loading the ticket, setting the assignee and saving checks "still unassigned?" in C# before the write, so two advisors can both pass the check and the second silently overwrites the first. A single raw SQL statement (`UPDATE … WHERE id = (SELECT … FOR UPDATE SKIP LOCKED) RETURNING id`) avoids retries and is how job queues are usually built in PostgreSQL, but it is PostgreSQL-only, cannot run in the SQLite test suite, and is not checked by the compiler. At this project's scale retries are rare, so the conditional update wins.
- Staff ticket actions live in a separate `StaffTicketService` rather than the customer `TicketService`. Every customer method filters by the customer's ID, and staff methods do not; keeping them apart means a customer page cannot call a staff method by mistake and skip that ownership check.
- The advisor folder uses an advisor-only policy even though "Take next ticket" also refuses staff without a `Level`. The `Level` check relies on a rule enforced only in the staff service (see above), and the folder's later pages (viewing, replying, escalating) have no `Level` check of their own. Razor Pages applies policies per page, not per handler, which is also why Managers get their own ticket page instead of sharing the advisor folder.
- Role-based landing uses a redirect-only Home page rather than deciding in the login page. In the request that signs someone in, their identity is not loaded yet, so the login would need an extra database lookup to find the role; the logo and footer would also need the same rule. Home runs on the next request, where the role is already available, and keeps the rule in one place. The cost is one extra redirect after sign-in.
- Managers see individual tickets in V1 through one viewer shared with advisors, rather than waiting for a Manager page of their own. Policies on nested folders stack, so a page inside the advisor folder could never admit a Manager; the viewer therefore has its own folder and its own policy. Sharing the page is safe because every write is checked in the service by rules that do not depend on the role alone.
- Any advisor or Manager can view any ticket ("lenient viewing"). Limiting viewing to the assigned advisor ("need to know") was considered, but it breaks real work: a customer quoting an old ticket number, an advisor checking a ticket they escalated, a Manager monitoring. Restricting *actions* to the owner keeps the risk low. A finer rule (for example, viewing limited by level or by team) can be added in the service later without changing the page.
- The ticket-number lookup submits to "My tickets" rather than to the viewer. Only the page that owns the box can show it again with the error and the typed number; the viewer's address carries the number in the path (`/TicketViewer/1234`), which a GET form cannot produce. The lookup uses a GET request because it only reads, so it needs no antiforgery token and the address can be bookmarked. The existence check asks the database "does this ticket exist?" rather than loading the whole ticket and throwing it away.
- Resolving is allowed only from AwaitingInteraction, checked by status rather than by loading the last public message and checking its author. Both express "the advisor spoke last", and the status check needs no extra query and matches how `CanReply` works. It depends on statuses changing only through replies (see Ticket statuses).
- One `Closed` status covers customer and staff closes, rather than `ClosedByUser` plus `ClosedByStaff`. Both behave identically (terminal, no replies), and two values would make every "is it closed?" rule list both, failing open when one is forgotten. Who closed a ticket is audit data: the required note records it for staff closes, and the ticket history table will record it for customers *(second pass)*.
- Resolve and close are separate actions, not one form with a status dropdown. Resolve carries no text (the advisor's last reply is the message to the customer), while close needs an internal note; one shared text box would sometimes be customer-visible and sometimes internal, and the "note required only when closing" rule would need hand-written validation. Separate forms keep one handler per action and one service method per action.
- A closed ticket stays assigned. Closed tickets are neither takeable nor listed in "My tickets", so clearing the assignee would change nothing, and it would lose who owned the ticket at the end.
- Escalation may skip levels (once more levels exist, L1 could go straight to L3), rather than only one step at a time. The one-step rule was considered; it is easy to enforce but adds a rule to keep track of for little gain, and Managers monitor escalations. The level order is what the rule relies on, so the `Level` enum is ordered by seniority and must never be renumbered.
- Any assigned advisor can close for abuse, not only L2. Requiring escalation first would leave an L1 stuck with an abusive conversation; the required note makes misuse visible, and Managers reviewing closes belongs to the second-pass Manager UI.

## Open questions
- Staff email: corporate domain vs free addresses for the demo
- Whether SLA deadlines should count business days only, and how holidays are handled
- Demo access with mandatory TOTP: an interviewer logging in as a demo advisor cannot be expected to enrol an authenticator for someone else's account. Options: exempt demo accounts behind a clearly named setting, show the demo account's current code on the demo login page, let visitors enrol their own authenticator on first login, or keep TOTP mandatory and demonstrate it in a recording. Exempting demo accounts also weakens the staff password policy's reasoning (see Decisions and alternatives).
- Whether an advisor may hold unlimited active tickets. If a cap is added, `TakeNextTicketAsync` must enforce it; hiding the button does not.
- Managers can open any ticket in the viewer in V1, but have no ticket list and no lookup box yet (the box sits on the advisor dashboard). Open: whether the Manager ticket list is V1 or part of the second-pass Manager UI, and whether Admins see tickets at all.
- Auto-close (second pass) needs a background job and a record of when the ticket was resolved (a `ResolvedAt` column or the history table; `UpdatedAt` will not do, because customer replies change it). System closes use the same `Closed` status.
- Demo dashboard content: nothing seeds tickets, so a visitor logging in as a demo advisor sees an empty queue. Options: seed sample tickets for the demo deployment only, or ask visitors to raise a ticket as a customer first.
