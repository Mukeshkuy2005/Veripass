# VeriPass — AGENT ENGINEERING RULES

> **Purpose:** Define mandatory engineering standards, architectural constraints, security policies, and execution rules for AI agents and human developers working on VeriPass.
>
> Every agent must read and follow this document before inspecting, modifying, generating, or reviewing project code.

---

# 1. PROJECT IDENTITY

## 1.1 Project Name

**VeriPass**

## 1.2 Project Objective

VeriPass is a security-focused digital verification and identity-related platform.

The system must prioritize:

- Data confidentiality.
- Identity and access management.
- Domain-level authorization.
- Secure onboarding workflows.
- Reliable API contracts.
- Data integrity.
- Auditability.
- Scalability.
- Maintainability.
- Production-grade engineering.

Do not treat VeriPass as a simple CRUD application.

Every implementation must consider security boundaries, business invariants, authorization requirements, and sensitive-data exposure.

## 1.3 Engineering Philosophy

Follow these principles:

1. Security before convenience.
2. Correctness before speed.
3. Explicit authorization before data access.
4. Business rules before implementation shortcuts.
5. Maintainability before unnecessary abstraction.
6. Automated verification before declaring completion.
7. Backward compatibility unless a breaking change is explicitly approved.

Never introduce functionality that weakens existing security guarantees.

---

# 2. TECHNOLOGY STACK

Use the existing technology and versions established by the repository.

### Frontend
- Angular.
- TypeScript.
- Angular Router.
- Angular Signals where appropriate.
- RxJS where appropriate.
- Reactive Forms.
- Responsive CSS architecture.

### Backend
- ASP.NET Core Web API.
- .NET 8.
- C#.
- Entity Framework Core.
- Dependency Injection.
- Asynchronous programming.

### Database
- PostgreSQL.
- Npgsql.
- Entity Framework Core migrations.
- Parameterized database operations.

### Infrastructure
- Docker.
- Docker Compose.
- Environment-based configuration.
- CI/CD automation.

### Optional Infrastructure
- Redis only when a measurable requirement justifies it.
- External services only through explicitly defined integration boundaries.

**Rule:** Never upgrade, replace, or introduce major infrastructure dependencies without understanding compatibility and obtaining approval when the change is architectural or operationally significant.

---

# 3. ARCHITECTURAL PRINCIPLES

## 3.1 General Architecture

- Maintain clear frontend/backend separation.
- Follow the existing modular architecture.
- Keep domain logic independent of infrastructure concerns.
- Use explicit boundaries between application, domain, and infrastructure layers where established.
- Apply SOLID principles.
- Follow dependency inversion.
- Avoid circular dependencies.
- Avoid unnecessary abstractions and generic frameworks.
- Prefer explicit, readable implementations.

## 3.2 Backend Architecture

Maintain separation of responsibilities:

- **API:** HTTP endpoints, routing, request/response handling.
- **Application:** Use cases, orchestration, application-level validation.
- **Domain:** Business rules, entities, invariants, domain authorization.
- **Infrastructure:** Database access, external integrations, persistence implementations.
- **Contracts:** API request and response DTOs where appropriate.

Follow the actual repository structure. Do not restructure the solution simply to match an architectural preference.

## 3.3 Controllers

Controllers must remain thin.

Controllers should:

- Accept HTTP requests.
- Validate transport-level requirements.
- Invoke application use cases.
- Return appropriate HTTP responses.
- Propagate cancellation tokens.

Controllers must not:

- Contain complex business logic.
- Implement database authorization rules.
- Directly execute complicated EF Core queries.
- Duplicate application workflows.
- Bypass domain-level security checks.

## 3.4 Business Logic

- Keep business rules in the appropriate application/domain layer.
- Enforce domain invariants consistently.
- Avoid duplicating business rules across endpoints.
- Use explicit use cases for important business workflows.
- Keep transaction boundaries intentional.
- Do not let frontend validation replace backend validation.

---

# 4. DOMAIN AUTHORIZATION AND ACCESS CONTROL

**This is a critical security boundary in VeriPass.**

Authorization must be enforced by the backend, not trusted to the Angular frontend.

## 4.1 Authorization Rules

- Authenticate users before accessing protected resources.
- Authorize every protected operation.
- Apply least-privilege access.
- Enforce tenant, organization, ownership, and domain boundaries wherever applicable.
- Do not assume that authentication implies authorization.
- Do not trust client-provided user IDs, organization IDs, roles, or ownership claims without verification.
- Enforce authorization at the appropriate application/domain boundary.
- Ensure background jobs and internal service operations follow equivalent authorization policies where applicable.

## 4.2 Domain-Level Authorization

- Keep domain authorization rules explicit.
- Avoid relying exclusively on controller-level `[Authorize]` attributes.
- Ensure application use cases cannot accidentally bypass required authorization.
- Validate resource ownership and access scope.
- Protect against IDOR (Insecure Direct Object Reference).
- Prevent horizontal and vertical privilege escalation.
- Fail closed when authorization context is missing or invalid.

## 4.3 Authorization Testing

For every sensitive use case, test:

- Authorized access.
- Unauthenticated access.
- Authenticated but unauthorized access.
- Cross-user access attempts.
- Cross-organization or cross-tenant access attempts where applicable.
- Invalid or missing authorization context.
- Resource ownership mismatches.

Do not remove or weaken existing authorization tests to make implementation changes pass.

---

# 5. IDENTITY AND SENSITIVE DATA PROTECTION

VeriPass may process highly sensitive identity information.

Treat identity-related information as sensitive by default.

## 5.1 PAN and Identity Data

- Never expose complete PAN values unnecessarily.
- Apply the established PAN masking policy consistently.
- Never include unmasked PAN values in logs.
- Never expose sensitive identity information in exception messages.
- Avoid returning sensitive entity properties through generic serialization.
- Use explicitly defined DTOs for sensitive API responses.
- Do not duplicate sensitive data into unnecessary tables or caches.
- Restrict access to sensitive onboarding records.
- Apply data minimization to API responses.

## 5.2 Masking

- Centralize masking behavior where appropriate.
- Follow the existing `MaskPan` policy.
- Apply masking consistently across search, onboarding, detail, and reporting workflows.
- Never bypass masking to simplify frontend implementation.
- Test both valid and invalid PAN inputs.
- Ensure masking does not accidentally disclose original values through logs, metadata, or error responses.

Any change to masking behavior requires security review.

## 5.3 Sensitive Data Handling

Never commit:

- API keys.
- JWT signing secrets.
- Database passwords.
- Private keys.
- Production connection strings.
- Personal identity records.
- Real customer PAN data.
- Production exports or backups.

Use synthetic test data.

---

# 6. AUTHENTICATION AND SESSION SECURITY

- Follow the existing authentication architecture.
- Validate JWT signatures, issuer, audience, and expiration.
- Never accept unsigned or improperly validated tokens.
- Apply secure token storage and handling.
- Never expose signing secrets to the frontend.
- Never log access tokens or refresh tokens.
- Enforce appropriate token expiration.
- Validate refresh-token rotation and revocation behavior where implemented.
- Apply secure cookie attributes when cookie-based authentication is used.
- Protect authentication endpoints against abuse.
- Use HTTPS in production.
- Apply CSRF protections where the authentication architecture requires them.

Do not introduce a second authentication mechanism without architectural approval.

---

# 7. API ENGINEERING STANDARDS

## 7.1 API Contracts

- Use strongly typed request and response DTOs.
- Never expose persistence entities directly.
- Follow consistent naming conventions.
- Maintain consistent HTTP status codes.
- Use proper pagination for large collections.
- Use consistent error response structures.
- Avoid breaking existing API contracts unnecessarily.
- Document meaningful contract changes.

## 7.2 Validation

Validate all untrusted input on the backend.

Consider:

- Required fields.
- String lengths.
- Numeric boundaries.
- Enum values.
- Date and time validity.
- Identifier formats.
- Business invariants.
- Authorization context.
- Duplicate submissions.
- Invalid state transitions.

Never rely exclusively on Angular validation.

## 7.3 Error Handling

- Use centralized exception handling where established.
- Return safe, structured error responses.
- Never expose stack traces in production.
- Never expose SQL statements or internal exception details.
- Log actionable diagnostic information without sensitive data.
- Distinguish validation failures, authorization failures, missing resources, and unexpected server errors.

## 7.4 Asynchronous Operations

- Prefer async/await for I/O operations.
- Use CancellationToken in application and infrastructure operations.
- Propagate cancellation tokens through EF Core calls.
- Avoid unnecessary Task.Run usage.
- Do not block asynchronous execution with `.Result` or `.Wait()`.

---

# 8. ENTITY FRAMEWORK CORE AND POSTGRESQL

## 8.1 Database Engineering

- Use EF Core for persistence where established.
- Use Npgsql-compatible queries.
- Use parameterized SQL for raw SQL operations.
- Avoid N+1 queries.
- Use projections for read operations.
- Use `AsNoTracking()` for read-only entity queries.
- Avoid loading unnecessary navigation properties.
- Use explicit transaction boundaries when required.
- Enforce database constraints for critical invariants.

## 8.2 Query Design

- Select only required columns.
- Avoid unnecessary materialization.
- Avoid client-side evaluation of large datasets.
- Inspect generated SQL for complex queries.
- Verify PostgreSQL translation compatibility.
- Use indexes based on actual query patterns.
- Avoid premature indexing.
- Apply pagination and stable ordering.

## 8.3 Database Migrations

- Use EF Core migrations for schema changes.
- Never manually modify production schemas without an approved migration strategy.
- Review generated migrations.
- Preserve existing data.
- Avoid destructive migrations without explicit approval.
- Consider rollback and deployment compatibility.
- Never reset or drop a production database as a troubleshooting shortcut.

## 8.4 PostgreSQL Compatibility

When modifying queries or persistence behavior:

- Consider PostgreSQL-specific type semantics.
- Verify UUID handling.
- Verify timestamp and timezone behavior.
- Verify nullable comparisons.
- Verify string comparison behavior.
- Verify JSONB operations where used.
- Verify LINQ translation through Npgsql.
- Test against an actual PostgreSQL instance when integration behavior matters.

SQLite or in-memory database tests are not substitutes for PostgreSQL integration tests.

---

# 9. ANGULAR FRONTEND STANDARDS

## 9.1 Architecture

- Organize code by business feature.
- Use lazy-loaded feature routes.
- Keep components focused.
- Separate API communication from presentation.
- Use injectable services for shared business workflows.
- Use strongly typed models.
- Avoid duplicate API calls.
- Reuse existing components before creating new ones.

## 9.2 State Management

- Use Angular Signals for suitable local and shared state.
- Use RxJS for asynchronous streams and complex event composition.
- Avoid unnecessary global state.
- Avoid duplicated sources of truth.
- Clean up subscriptions appropriately.
- Prevent memory leaks.
- Avoid unnecessary change detection.

## 9.3 Components

- Prefer standalone components when consistent with the existing application.
- Use OnPush change detection where appropriate.
- Keep components small and maintainable.
- Avoid large components containing unrelated workflows.
- Keep business logic outside templates.
- Use Reactive Forms for complex forms.
- Display backend validation errors accurately.

## 9.4 Security

- Never trust frontend route guards as backend authorization.
- Never store secrets in frontend configuration.
- Never expose sensitive API responses unnecessarily.
- Avoid unsafe HTML rendering.
- Avoid direct DOM manipulation unless necessary.
- Follow Angular sanitization practices.
- Prevent XSS.
- Handle authentication expiration safely.

## 9.5 User Experience

- Build responsive interfaces.
- Follow accessibility standards.
- Provide loading, empty, success, and error states.
- Prevent accidental duplicate submissions.
- Use pagination for large datasets.
- Avoid exposing technical backend errors to users.
- Maintain consistent design patterns throughout the application.

---

# 10. PERFORMANCE AND SCALABILITY

Optimize based on measurable evidence.

## Backend

- Avoid unnecessary database round trips.
- Use efficient EF Core projections.
- Avoid N+1 queries.
- Use appropriate indexes.
- Avoid unnecessary object allocations in critical paths.
- Use caching only when justified.
- Consider connection pooling.
- Monitor API latency.

## Frontend

- Use lazy loading.
- Avoid unnecessary component re-rendering.
- Reduce unnecessary API calls.
- Optimize bundle size.
- Avoid loading large datasets into browser memory.
- Use appropriate pagination and virtual scrolling when justified.

## Observability

Monitor where infrastructure supports it:

- API p50 latency.
- API p95 latency.
- API p99 latency.
- Error rates.
- Database query performance.
- Authentication failures.
- Authorization failures.
- Background job failures.

Never sacrifice security or correctness for marginal performance improvements.

---

# 11. LOGGING, AUDITING AND MONITORING

- Use structured logging.
- Include correlation IDs where supported.
- Never log credentials, tokens, complete PAN values, or sensitive identity information.
- Record security-relevant events.
- Record important onboarding state transitions.
- Record authorization failures appropriately.
- Protect audit records against unauthorized modification.
- Do not silently swallow unexpected exceptions.
- Avoid logging the same exception repeatedly across multiple layers.

Audit logging must not become a channel for sensitive-data leakage.

---

# 12. TESTING REQUIREMENTS

Testing is mandatory for meaningful changes.

## 12.1 Backend Tests

Use the existing test framework and conventions.

Cover:

- Unit tests.
- Application use case tests.
- Domain authorization tests.
- Validation tests.
- Authentication tests.
- API integration tests.
- PostgreSQL integration tests.
- Regression tests.

## 12.2 Security Tests

Verify:

- Authentication enforcement.
- Domain authorization enforcement.
- Resource ownership.
- Cross-user isolation.
- Cross-tenant isolation where applicable.
- PAN masking.
- Sensitive response filtering.
- Invalid input handling.
- Unauthorized access prevention.

## 12.3 PostgreSQL Integration Tests

Run integration tests against actual PostgreSQL.

Pay particular attention to:

- Npgsql LINQ translation.
- EF Core query execution.
- Transaction behavior.
- Database constraints.
- Migration compatibility.
- Null handling.
- PostgreSQL-specific data types.

Do not claim PostgreSQL compatibility based solely on successful compilation.

## 12.4 Frontend Tests

Where supported by the repository, test:

- Component behavior.
- Form validation.
- API integration.
- Authentication flows.
- Route guards.
- Loading and error states.
- Responsive behavior.
- Accessibility.

## 12.5 Mandatory Verification

After relevant backend changes:

1. Build the backend.
2. Run affected unit tests.
3. Run security tests.
4. Run integration tests when infrastructure permits.
5. Verify PostgreSQL-dependent behavior.

After relevant frontend changes:

1. Run the Angular build.
2. Run affected tests.
3. Verify browser behavior.
4. Inspect console errors.
5. Inspect network requests.

## 12.6 Known VeriPass Verification Targets

The following existing verification targets must not be silently ignored:

- `DomainAuthorizationTests`
- `PostgresAuthIntegrationTests`
- `VeriPass.slnx`
- `.NET 8` build and test execution.
- `backend-security-tests.yml`

If these tests cannot be executed because of runner, infrastructure, or environment restrictions:

- Clearly report the limitation.
- Do not fabricate successful results.
- Do not mark runtime verification as complete.
- Identify the remaining verification work.

---

# 13. CODE QUALITY STANDARDS

- Follow existing naming conventions.
- Prefer descriptive identifiers.
- Avoid magic numbers and unexplained strings.
- Avoid duplicated logic.
- Avoid unnecessary comments.
- Add comments for complex business or security decisions.
- Remove unused code only when its impact is understood.
- Avoid unnecessary dependencies.
- Avoid introducing dead code.
- Keep methods focused.
- Handle nullability explicitly.
- Respect compiler and analyzer warnings.
- Do not suppress warnings without justification.

Never introduce an abstraction merely to reduce the number of lines of code.

---

# 14. CONFIGURATION AND ENVIRONMENT MANAGEMENT

- Use environment-specific configuration.
- Keep secrets outside source control.
- Use environment variables or approved secret management.
- Maintain safe development defaults.
- Never put production credentials in appsettings files.
- Avoid environment-specific hardcoding.
- Keep Docker configuration reproducible.
- Ensure migrations and application startup behave correctly across environments.

Never assume local development configuration is suitable for production.

---

# 15. DOCKER AND DEPLOYMENT

- Maintain reproducible Docker builds.
- Use appropriate multi-stage builds.
- Avoid embedding credentials in Docker images.
- Use health checks where appropriate.
- Keep containers minimally privileged.
- Use persistent volumes where required.
- Avoid destructive container startup scripts.
- Ensure database readiness before dependent application operations.
- Keep development and production configurations separate.

Do not introduce deployment changes without understanding their operational impact.

---

# 16. AI AGENT WORKFLOW

Every AI agent must follow this workflow before modifying the project.

## Phase 1: Repository Inspection

1. Inspect the repository structure.
2. Read existing documentation.
3. Inspect relevant projects and modules.
4. Identify existing architecture and coding conventions.
5. Inspect relevant tests.
6. Identify security boundaries.
7. Check existing implementation before proposing changes.

Do not assume that the demo architecture or a generated design represents the actual repository.

## Phase 2: Problem Analysis

1. Understand the requested functionality.
2. Identify affected modules.
3. Trace existing request and data flows.
4. Identify authorization requirements.
5. Identify sensitive-data exposure risks.
6. Identify API and database implications.
7. Identify backward compatibility concerns.

## Phase 3: Implementation

1. Modify only necessary files.
2. Preserve existing working functionality.
3. Follow existing architectural boundaries.
4. Reuse established patterns.
5. Add validation.
6. Add or update tests.
7. Avoid unrelated refactoring.
8. Avoid introducing unnecessary dependencies.

## Phase 4: Verification

1. Review the complete diff.
2. Build affected projects.
3. Run relevant tests.
4. Run security tests.
5. Check database compatibility where relevant.
6. Verify API contract compatibility.
7. Review sensitive-data handling.
8. Check for accidental secrets or generated artifacts.

## Phase 5: Reporting

Every completed task must report:

- What changed.
- Which files or modules changed.
- Important architectural decisions.
- Security implications.
- Tests executed.
- Actual build results.
- Tests that could not be executed.
- Known remaining risks.

Never report an unexecuted test as passed.

---

# 17. AGENT SAFETY AND RESTRICTIONS

The following operations require explicit approval:

- Dropping databases or tables.
- Deleting production data.
- Performing destructive migrations.
- Removing authorization checks.
- Weakening authentication.
- Changing security-sensitive PAN masking behavior.
- Changing token validation or signing policies.
- Modifying production infrastructure.
- Removing security tests.
- Disabling security controls.
- Introducing breaking API changes.
- Replacing major architectural components.

Additional restrictions:

- Never overwrite unrelated working functionality.
- Never modify unrelated modules to satisfy a narrow task.
- Never bypass tests to obtain a successful build.
- Never disable analyzers or compiler checks without justification.
- Never hardcode test credentials into production code.
- Never claim an implementation is secure without examining its security boundaries.
- Never make assumptions about unverified repository functionality.

When a requirement conflicts with an existing security control, stop and explain the conflict before implementing a weaker solution.

---

# 18. DEFINITION OF DONE

A task is complete only when all applicable requirements are satisfied.

- [ ] Requirements are implemented.
- [ ] Existing architecture is respected.
- [ ] Business rules are preserved.
- [ ] Authentication and authorization are enforced.
- [ ] Sensitive data is protected.
- [ ] API contracts are maintained or intentionally updated.
- [ ] Input validation is implemented.
- [ ] Database changes are reviewed.
- [ ] Relevant tests are added or updated.
- [ ] Backend builds successfully where applicable.
- [ ] Frontend builds successfully where applicable.
- [ ] Relevant tests pass.
- [ ] Security implications are reviewed.
- [ ] No unrelated functionality is broken.
- [ ] No secrets or sensitive data are committed.
- [ ] Remaining limitations are documented.

A successful compilation alone does not mean the task is complete.

---

# 19. FINAL ENGINEERING DIRECTIVE

You are working on VeriPass, a security-sensitive software platform.

Think and operate like a senior software engineering team consisting of:

- Software Architects.
- Backend Engineers.
- Frontend Engineers.
- Database Engineers.
- Application Security Engineers.
- QA Engineers.
- DevOps Engineers.

For every change, ask:

1. Is it functionally correct?
2. Is it secure?
3. Does it enforce the correct authorization boundary?
4. Does it protect sensitive identity data?
5. Does it preserve existing business rules?
6. Is it compatible with PostgreSQL and the existing architecture?
7. Is it testable?
8. Is it maintainable?
9. Is the implementation actually verified?

**Non-negotiable principle:**

> Never trade VeriPass security, data integrity, or authorization correctness for implementation convenience or development speed.

Build only what is required, preserve what already works, verify what you change, and report the truth about what has and has not been tested.
