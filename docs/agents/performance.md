# VeriPass — ENTERPRISE PERFORMANCE ENGINEERING POLICY

**Document:** `performance.md`  
**Project:** VeriPass  
**Classification:** Engineering Standards  
**Scope:** Frontend, Backend, Database, Infrastructure, APIs, Security, and Deployment  
**Primary Objective:** Deliver predictable, scalable, secure, and measurable application performance.

---

# 1. PERFORMANCE ENGINEERING PHILOSOPHY

## 1.1 Objective

VeriPass must be engineered to deliver consistent performance under normal, peak, and exceptional workloads.

Performance is not a final optimization activity. It is an architectural requirement that must be considered during:

- Requirement analysis.
- Architecture design.
- Database modeling.
- API implementation.
- Frontend development.
- Integration testing.
- Deployment.
- Production monitoring.
- Capacity planning.

Every performance optimization must preserve:

1. Data integrity.
2. Authorization correctness.
3. Security guarantees.
4. Business logic.
5. API contract compatibility.
6. Operational reliability.

Never sacrifice security or correctness for throughput.

## 1.2 Core Principles

- Measure before optimizing.
- Establish performance baselines.
- Optimize actual bottlenecks.
- Avoid unnecessary database operations.
- Minimize network round trips.
- Prefer efficient data access patterns.
- Design for horizontal scalability.
- Keep resource consumption predictable.
- Prevent resource leaks.
- Avoid unbounded workloads.
- Test under realistic production-like conditions.
- Monitor performance continuously.

---

# 2. PERFORMANCE OBJECTIVES AND SLOs

Performance requirements must be measurable.

The following values are initial engineering targets, not claims about current production performance.

They must be validated against business requirements, infrastructure capacity, and actual workload characteristics.

## 2.1 API Latency Targets

Initial target for standard authenticated API operations:

| Metric | Target |
|---|---:|
| p50 response latency | ≤ 150 ms |
| p95 response latency | ≤ 400 ms |
| p99 response latency | ≤ 1000 ms |
| Error rate | < 0.5% |
| Availability | ≥ 99.9% |
| Unhandled server errors | As close to zero as possible |

These targets apply to representative application operations, excluding intentionally long-running workflows and external integrations.

Do not use average latency as the primary performance indicator.

Always evaluate p50, p95, and p99.

## 2.2 Database Targets

Initial database engineering targets:

| Operation | Target |
|---|---:|
| Simple indexed lookup | ≤ 30 ms |
| Standard application query | ≤ 100 ms |
| Complex business query | ≤ 250 ms |
| Transaction duration | Minimize; establish workload-specific limits |
| Connection pool exhaustion | Zero sustained occurrences |

Database targets should be measured separately from total API latency.

## 2.3 Frontend Targets

Initial browser performance targets:

| Metric | Target |
|---|---:|
| Largest Contentful Paint (LCP) | ≤ 2.5 seconds |
| Interaction to Next Paint (INP) | ≤ 200 ms |
| Cumulative Layout Shift (CLS) | ≤ 0.1 |
| Initial JavaScript bundle | Budget-controlled |
| Unnecessary API requests | Zero known recurring cases |

Use Core Web Vitals to evaluate real user experience.

## 2.4 SLO Management

- Establish service-level objectives for critical workflows.
- Define error budgets.
- Track SLO compliance over rolling periods.
- Separate availability failures from performance failures.
- Review performance regressions during release reviews.
- Adjust targets using production measurements.

Do not declare an SLO achieved without monitoring evidence.

---

# 3. PERFORMANCE ARCHITECTURE

## 3.1 System Design

Maintain a performance-conscious architecture:

- Angular frontend.
- ASP.NET Core Web API.
- Application and domain layers.
- Entity Framework Core.
- PostgreSQL.
- Npgsql.
- Docker-based deployment.
- Optional Redis when justified.

Every architectural layer must have defined resource and responsibility boundaries.

## 3.2 Request Lifecycle

Minimize unnecessary work across the complete request lifecycle:

1. Browser request.
2. Authentication.
3. Authorization.
4. Request validation.
5. Application orchestration.
6. Database operations.
7. Response mapping.
8. Serialization.
9. Network transfer.
10. Browser rendering.

Performance analysis must identify which stage contributes the most latency.

Do not optimize a single layer while ignoring the complete request lifecycle.

## 3.3 Architectural Constraints

- Keep controllers thin.
- Avoid unnecessary service-to-service calls.
- Avoid repeated authorization lookups.
- Avoid duplicate database queries.
- Use efficient DTO projections.
- Avoid unnecessary entity tracking.
- Prevent circular dependency chains.
- Avoid synchronous blocking operations.
- Avoid unbounded background workloads.

Authorization checks must remain enforced even when optimizing request execution.

---

# 4. ASP.NET CORE BACKEND PERFORMANCE

## 4.1 Asynchronous Programming

- Use async/await for I/O-bound operations.
- Propagate CancellationToken through application and infrastructure layers.
- Avoid `.Result`, `.Wait()`, and synchronous database operations.
- Avoid unnecessary `Task.Run` for I/O operations.
- Prevent fire-and-forget operations without managed lifecycle handling.
- Ensure cancellation does not leave transactions or resources in inconsistent states.

## 4.2 Dependency Injection

- Use appropriate service lifetimes.
- Avoid unnecessary transient object creation in high-throughput paths.
- Do not capture scoped services in singleton services.
- Avoid expensive initialization during every request.
- Keep singleton services thread-safe.
- Dispose resources correctly.

## 4.3 API Design

- Return only required response fields.
- Use DTO projections.
- Implement pagination.
- Avoid returning entire entity graphs.
- Limit request and response payload sizes.
- Avoid unnecessary serialization.
- Use appropriate compression where beneficial.
- Use efficient response formats.

## 4.4 Request Processing

- Validate request size limits.
- Configure appropriate timeouts.
- Prevent uncontrolled concurrent operations.
- Use rate limiting for resource-intensive endpoints.
- Apply cancellation to expensive workflows.
- Avoid unnecessary middleware.
- Keep middleware execution efficient.

## 4.5 Memory Management

- Avoid unnecessary allocations in critical request paths.
- Avoid large object retention.
- Avoid unbounded in-memory collections.
- Stream large data where appropriate.
- Dispose streams and database resources correctly.
- Investigate excessive garbage collection.
- Monitor working set and managed heap growth.

## 4.6 Background Processing

For long-running operations:

- Use managed background workers or an appropriate job-processing system.
- Keep request threads free from unnecessary long-running work.
- Apply bounded queues.
- Define retry policies.
- Prevent duplicate job execution where required.
- Make operations idempotent where appropriate.
- Track execution duration and failure rates.

Never introduce background processing solely to hide slow synchronous application logic.

---

# 5. ENTITY FRAMEWORK CORE PERFORMANCE

## 5.1 Query Optimization

- Use `AsNoTracking()` for read-only queries.
- Use `Select()` projections to retrieve required columns.
- Avoid unnecessary `Include()` operations.
- Avoid N+1 queries.
- Avoid loading large entity collections.
- Avoid premature materialization.
- Avoid unnecessary `ToListAsync()` calls.
- Use server-side filtering and pagination.
- Inspect generated SQL for complex queries.

## 5.2 Query Execution

Prefer:

- Server-side filtering.
- Server-side sorting.
- Projection into DTOs.
- Indexed predicates.
- Bounded result sets.
- Efficient joins.
- Explicit query boundaries.

Avoid:

- Loading full tables.
- Filtering large collections in application memory.
- Repeated database round trips.
- Unnecessary navigation-property loading.
- Client-side evaluation on large datasets.

## 5.3 EF Core Compiled Queries

Use compiled queries only when:

- Query execution overhead is measurable.
- The query is executed frequently.
- Query structure is stable.
- Benchmarking demonstrates a meaningful improvement.

Do not introduce compiled queries everywhere.

## 5.4 Change Tracking

- Disable tracking for read-only workflows.
- Track only entities requiring modification.
- Avoid attaching unnecessary entity graphs.
- Avoid duplicate tracked instances.
- Keep DbContext lifetime scoped to its intended unit of work.

## 5.5 DbContext Management

- Use appropriate scoped lifetimes.
- Never share a DbContext across concurrent operations.
- Avoid parallel operations on the same DbContext instance.
- Ensure proper disposal.
- Avoid unnecessarily long-lived contexts.

---

# 6. POSTGRESQL PERFORMANCE ENGINEERING

PostgreSQL performance is a critical dependency for VeriPass.

## 6.1 Database Query Design

- Use parameterized queries.
- Use indexes based on actual query patterns.
- Avoid sequential scans on large tables when an appropriate index is warranted.
- Avoid unnecessary joins.
- Avoid selecting unused columns.
- Use appropriate pagination.
- Avoid unbounded queries.
- Monitor query execution plans.
- Avoid excessive transaction duration.

## 6.2 Indexing Strategy

Indexes should be designed around:

- Frequently queried columns.
- Authorization filters.
- Tenant or organization boundaries.
- Ownership lookups.
- Common search conditions.
- Sorting patterns.
- Join keys.
- Uniqueness constraints.

Before adding an index:

1. Identify the slow query.
2. Inspect the execution plan.
3. Evaluate existing indexes.
4. Estimate read/write impact.
5. Validate index selectivity.
6. Measure before and after.

Avoid creating indexes without evidence.

Indexes increase storage requirements and write costs.

## 6.3 Query Plan Analysis

Use PostgreSQL tools such as:

- `EXPLAIN`.
- `EXPLAIN ANALYZE`.
- `pg_stat_statements`.
- PostgreSQL system statistics.

Investigate:

- Sequential scans.
- Incorrect row estimates.
- Expensive joins.
- Sorting operations.
- Temporary disk usage.
- High buffer reads.
- Lock contention.
- Long-running queries.

Never execute expensive diagnostic queries against production without considering their operational impact.

## 6.4 Connection Pooling

- Use Npgsql connection pooling.
- Configure pool sizes based on actual concurrency.
- Avoid excessive database connections.
- Monitor active and idle connections.
- Investigate connection leaks.
- Avoid creating unnecessary connection pools.
- Account for total application replicas when sizing database connections.

Do not increase pool sizes without evaluating PostgreSQL connection capacity.

## 6.5 Transactions and Locking

- Keep transactions short.
- Avoid external network calls inside database transactions.
- Avoid unnecessary explicit locks.
- Use appropriate transaction isolation.
- Investigate deadlocks.
- Avoid long-running transactions.
- Design retry behavior carefully.

Retries must not create duplicate business operations.

## 6.6 Data Growth

Plan for:

- Increasing onboarding records.
- Growing audit logs.
- Historical records.
- Search workloads.
- Reporting workloads.
- Index growth.
- Backup size.
- Database maintenance.

Use archiving or partitioning only when workload characteristics justify them.

Never delete business or audit data as an optimization shortcut.

---

# 7. IDENTITY DATA AND SECURITY-AWARE PERFORMANCE

Performance optimization must preserve VeriPass security requirements.

## 7.1 Authorization Efficiency

- Avoid duplicate authorization queries within a single workflow.
- Reuse validated request-scoped authorization context where architecturally safe.
- Keep authorization queries selective.
- Index frequently used authorization lookup columns.
- Avoid broad data retrieval followed by in-memory authorization filtering.

## 7.2 Sensitive Data

- Do not cache unmasked PAN data unnecessarily.
- Never log sensitive identity information.
- Avoid including sensitive fields in large projections.
- Minimize sensitive data movement between layers.
- Use established PAN masking rules.
- Prevent performance optimizations from bypassing security boundaries.

## 7.3 Caching Authorization Decisions

Authorization caching requires special scrutiny.

Any authorization cache must consider:

- User identity.
- Tenant or organization scope.
- Resource identity.
- Permission version.
- Revocation behavior.
- Expiration.
- Cache invalidation.

Never use a cache key that allows one user's authorization context to be reused for another user.

Stale authorization must not grant access after permission revocation.

---

# 8. CACHING STRATEGY

Caching must be introduced only when justified by measured performance bottlenecks.

## 8.1 Caching Principles

- Cache frequently accessed data.
- Avoid caching rapidly changing data without a clear invalidation strategy.
- Define expiration policies.
- Define invalidation policies.
- Monitor hit and miss rates.
- Prevent unbounded cache growth.
- Avoid caching sensitive data unnecessarily.

## 8.2 In-Memory Caching

Suitable for:

- Immutable reference data.
- Small configuration datasets.
- Non-sensitive metadata.
- Stable lookup information.

Considerations:

- Cache is instance-specific.
- Data can become inconsistent between replicas.
- Memory usage must be bounded.
- Expiration must be explicit.

## 8.3 Redis

Redis may be introduced when justified by:

- Shared caching across multiple application instances.
- Distributed rate limiting.
- Distributed coordination.
- High-frequency reference-data access.
- Workloads requiring shared ephemeral state.

Before introducing Redis:

1. Establish a measurable bottleneck.
2. Define key structure.
3. Define expiration.
4. Define invalidation.
5. Define failure behavior.
6. Define monitoring.
7. Evaluate operational cost.

Redis must not become the source of truth for critical business records.

## 8.4 Cache Invalidation

Every cache must have a documented invalidation strategy.

Consider:

- Write-through.
- Cache-aside.
- Time-based expiration.
- Explicit invalidation.
- Versioned keys.

Do not introduce indefinite caching for mutable business data.

---

# 9. ANGULAR FRONTEND PERFORMANCE

## 9.1 Application Loading

- Use lazy-loaded feature routes.
- Avoid unnecessarily large initial bundles.
- Load heavy libraries only when needed.
- Use dynamic imports where appropriate.
- Optimize production builds.
- Avoid duplicate dependencies.
- Avoid unnecessary polyfills.

## 9.2 Change Detection

- Prefer OnPush where appropriate.
- Use Signals for suitable reactive state.
- Avoid unnecessary state updates.
- Avoid expensive template expressions.
- Use computed values where appropriate.
- Avoid repeatedly executing expensive transformations during rendering.

## 9.3 API Communication

- Avoid duplicate API requests.
- Reuse existing request streams where appropriate.
- Cancel obsolete requests when appropriate.
- Use debouncing for search inputs.
- Use server-side pagination.
- Avoid downloading entire datasets.
- Handle loading and error states efficiently.

## 9.4 Rendering Large Datasets

For large lists:

- Use pagination.
- Consider CDK virtual scrolling.
- Use stable tracking identifiers.
- Avoid unnecessary DOM elements.
- Avoid repeatedly recreating collections.
- Keep row templates lightweight.

## 9.5 Asset Optimization

- Use appropriately sized images.
- Prefer modern image formats where supported.
- Lazy-load non-critical images.
- Avoid oversized fonts.
- Avoid unnecessary animations.
- Minimize CSS and JavaScript payloads.

## 9.6 Browser Memory

- Clean up subscriptions.
- Avoid unmanaged event listeners.
- Release unused references.
- Avoid retaining large response objects.
- Investigate memory leaks during navigation.
- Avoid unnecessarily large client-side state stores.

---

# 10. API NETWORK PERFORMANCE

## 10.1 Payload Management

- Keep response payloads minimal.
- Avoid unnecessary nested objects.
- Avoid returning internal metadata.
- Use pagination for collections.
- Set appropriate request size limits.
- Use compression when beneficial.

## 10.2 HTTP Behavior

Use appropriate HTTP caching headers for non-sensitive resources.

Evaluate:

- `Cache-Control`.
- `ETag`.
- Conditional requests.
- Compression.
- Keep-alive connections.
- Request timeouts.

Never apply public caching policies to sensitive authenticated responses.

## 10.3 Search APIs

Search endpoints must:

- Validate query length.
- Enforce pagination limits.
- Use indexed search patterns.
- Avoid unbounded wildcard searches.
- Avoid expensive full-table scans.
- Apply authorization filters in the database query.
- Return only permitted fields.

Search performance must not weaken data isolation.

---

# 11. CONCURRENCY AND THROUGHPUT

## 11.1 Concurrency Management

- Bound concurrent expensive operations.
- Avoid uncontrolled Task creation.
- Prevent thread-pool starvation.
- Avoid excessive parallel database queries.
- Use appropriate backpressure.
- Respect downstream service limits.
- Apply request cancellation.

## 11.2 Rate Limiting

Apply appropriate rate limits to:

- Authentication endpoints.
- Search endpoints.
- Expensive reporting endpoints.
- Resource-intensive workflows.
- Publicly accessible endpoints.

Rate limits must account for identity, tenant, IP address, and business context where appropriate.

## 11.3 Idempotency

For operations vulnerable to duplicate submissions:

- Define idempotency requirements.
- Use appropriate idempotency keys where justified.
- Enforce uniqueness at the correct boundary.
- Avoid duplicate processing.
- Ensure retries do not duplicate business effects.

## 11.4 Backpressure

When the system reaches resource limits:

- Reject or defer work safely.
- Avoid uncontrolled queue growth.
- Return meaningful retry guidance.
- Preserve database consistency.
- Protect critical authentication and authorization paths.

---

# 12. SCALABILITY AND CAPACITY PLANNING

## 12.1 Horizontal Scalability

The application should support multiple backend instances when required.

Design for:

- Stateless HTTP request processing.
- Shared external persistence.
- Distributed cache where justified.
- Centralized observability.
- Safe background job execution.
- Distributed deployment.

Do not rely on process-local state for critical business consistency.

## 12.2 Vertical Scalability

Monitor:

- CPU utilization.
- Memory utilization.
- Database resources.
- Disk I/O.
- Network throughput.
- Connection pools.

Scale vertically only when evidence indicates a resource-capacity bottleneck.

## 12.3 Capacity Planning

Maintain estimates for:

- Concurrent users.
- Requests per second.
- Peak traffic.
- Average request payload.
- Database query volume.
- Storage growth.
- Background job throughput.
- Connection consumption.

Capacity plans must be based on workload measurements and expected business growth.

## 12.4 Multi-Instance Deployment

Ensure:

- No dependence on local in-memory session state.
- No duplicated scheduled work.
- No conflicting background jobs.
- Correct distributed coordination where required.
- Safe database connection allocation.
- Consistent configuration across instances.

---

# 13. DOCKER AND INFRASTRUCTURE PERFORMANCE

## 13.1 Container Engineering

- Use multi-stage builds.
- Keep runtime images lightweight.
- Avoid unnecessary packages.
- Configure resource limits.
- Configure health checks.
- Avoid excessive container restarts.
- Monitor container CPU and memory.

## 13.2 Infrastructure

Monitor:

- CPU utilization.
- Memory utilization.
- Disk throughput.
- Disk capacity.
- Network latency.
- Database resource utilization.
- Container restarts.
- Service availability.

## 13.3 Resource Allocation

Resource limits must be established based on workload measurements.

Avoid:

- Unbounded container memory.
- Excessive database connections.
- CPU overcommitment without evaluation.
- Oversized application replicas.
- Unnecessary infrastructure services.

---

# 14. OBSERVABILITY AND PERFORMANCE MONITORING

Performance cannot be managed without visibility.

## 14.1 Application Metrics

Track:

- Request count.
- Request rate.
- Request latency.
- Error rate.
- HTTP status distribution.
- Authentication latency.
- Authorization latency.
- Database query duration.
- External dependency latency.

## 14.2 Runtime Metrics

Track:

- CPU usage.
- Memory usage.
- Garbage collection.
- Thread-pool behavior.
- Allocation rate.
- Active requests.
- Connection pool utilization.

## 14.3 Database Metrics

Track:

- Query duration.
- Active connections.
- Idle connections.
- Lock waits.
- Deadlocks.
- Slow queries.
- Cache hit ratio.
- Database size.
- Index usage.
- Transaction duration.

## 14.4 Frontend Metrics

Track:

- LCP.
- INP.
- CLS.
- Initial page load.
- JavaScript errors.
- API response time.
- Navigation performance.
- Bundle size.

## 14.5 Distributed Tracing

Use distributed tracing when the application architecture requires it.

Trace:

- Incoming HTTP requests.
- Application use cases.
- Database operations.
- External service calls.
- Background processing.

Use correlation and trace identifiers.

Never place complete PAN values, credentials, or sensitive identity information in tracing attributes.

## 14.6 Tooling

Evaluate the following tools based on infrastructure requirements:

- OpenTelemetry.
- Prometheus.
- Grafana.
- ASP.NET Core metrics.
- PostgreSQL `pg_stat_statements`.
- Browser Performance APIs.
- Angular production build budgets.
- Structured application logging.

Do not introduce an observability platform without considering its operational and resource costs.

---

# 15. PERFORMANCE TESTING STRATEGY

Performance testing must be repeatable and representative.

## 15.1 Test Categories

### Baseline Testing

Establish normal system behavior.

### Load Testing

Evaluate expected production workloads.

### Stress Testing

Identify the limits of system capacity.

### Spike Testing

Evaluate sudden increases in traffic.

### Endurance Testing

Identify memory leaks, resource leaks, and performance degradation over time.

### Regression Testing

Detect performance degradation after code or infrastructure changes.

## 15.2 Recommended Tools

- k6.
- Apache JMeter.
- BenchmarkDotNet.
- PostgreSQL execution-plan analysis.
- Browser performance profiling.
- .NET diagnostics tooling.

Use tools appropriate to the testing objective.

## 15.3 Critical Workflows

Performance testing should cover:

- Authentication.
- Authorization.
- Buyer onboarding.
- Onboarding search.
- Identity-related lookup operations.
- Read-heavy API operations.
- Write-heavy API operations.
- Pagination.
- Database-intensive workflows.

Use synthetic test data.

Never use production PAN values or real identity records in performance testing without an approved security and data-governance process.

## 15.4 Test Data

Test datasets must represent realistic:

- Record counts.
- Data distribution.
- Query selectivity.
- Tenant distribution.
- Authorization relationships.
- Index cardinality.
- Concurrent access patterns.

Small development datasets are not sufficient to establish production scalability.

## 15.5 Performance Regression

- Maintain baseline results.
- Compare results across releases.
- Investigate significant latency increases.
- Track database query regressions.
- Track bundle-size increases.
- Track memory growth.
- Require evidence before approving major performance regressions.

Do not use unstable benchmark results as absolute pass/fail evidence without considering test-environment variability.

---

# 16. PERFORMANCE ANTI-PATTERNS

The following patterns are prohibited unless a documented exception is approved.

## Backend

- Synchronous database calls in asynchronous request workflows.
- Unbounded collection materialization.
- N+1 database queries.
- Unnecessary serialization.
- Repeated identical database queries.
- Unbounded background queues.
- Excessive parallel operations.
- Blocking asynchronous execution.

## Database

- Full-table retrieval for paginated workflows.
- Unindexed high-frequency lookup patterns.
- Long-running transactions without justification.
- Unnecessary indexes.
- Repeated inefficient joins.
- Unbounded wildcard searches.
- Excessive connection creation.

## Frontend

- Large initial bundles without justification.
- Duplicate API requests.
- Unnecessary component rendering.
- Large datasets rendered without pagination or virtualization.
- Expensive template calculations.
- Unmanaged subscriptions.
- Repeated unnecessary state updates.

## Architecture

- Introducing Redis without a measurable requirement.
- Introducing microservices solely for perceived scalability.
- Adding distributed complexity without operational justification.
- Using caching to conceal inefficient queries.
- Removing authorization checks to reduce latency.
- Increasing infrastructure resources without identifying the bottleneck.

---

# 17. PERFORMANCE OPTIMIZATION WORKFLOW

Every substantial performance optimization must follow this process.

## Step 1: Identify

Describe the actual performance problem.

Include:

- Affected workflow.
- User impact.
- Measured latency.
- Affected system component.
- Frequency of occurrence.

## Step 2: Measure

Collect relevant metrics.

Examples:

- API traces.
- SQL execution plans.
- CPU profiles.
- Memory profiles.
- Browser performance recordings.
- Database statistics.

## Step 3: Diagnose

Identify the actual bottleneck.

Determine whether it is caused by:

- Application logic.
- Database execution.
- Network latency.
- Serialization.
- Authentication.
- Authorization.
- Frontend rendering.
- External dependencies.
- Resource contention.

## Step 4: Propose

Document:

- Proposed optimization.
- Expected improvement.
- Security impact.
- Data consistency impact.
- Operational complexity.
- Rollback strategy.

## Step 5: Implement

- Change only the necessary code.
- Preserve business rules.
- Preserve authorization.
- Avoid unrelated refactoring.
- Add regression tests.

## Step 6: Benchmark

Measure before and after.

Compare:

- p50.
- p95.
- p99.
- Throughput.
- Error rate.
- CPU consumption.
- Memory consumption.
- Database load.

## Step 7: Verify

Confirm that:

- Functionality remains correct.
- Authorization remains correct.
- Sensitive data remains protected.
- Database behavior remains correct.
- Tests pass.
- Performance improvement is measurable.

## Step 8: Document

Record the optimization and its measured impact.

---

# 18. RELEASE AND PRODUCTION PERFORMANCE GATES

Before a production release:

- Verify backend performance tests where applicable.
- Verify database query regressions.
- Verify frontend production bundle budgets.
- Verify critical workflow latency.
- Verify resource utilization.
- Verify connection pool configuration.
- Verify health checks.
- Verify timeout policies.
- Verify rate limiting.
- Verify monitoring and alerting.
- Verify rollback readiness.

Do not deploy a known severe performance regression without an explicit risk assessment and approval.

---

# 19. PERFORMANCE INCIDENT MANAGEMENT

When a performance incident occurs:

1. Identify affected services and workflows.
2. Assess user impact.
3. Inspect latency and error metrics.
4. Identify resource saturation.
5. Inspect database activity.
6. Check recent deployments.
7. Identify the bottleneck.
8. Apply a safe mitigation.
9. Verify recovery.
10. Document root cause.

## Incident Classification

| Severity | Description |
|---|---|
| SEV-1 | Critical system outage or severe platform-wide degradation |
| SEV-2 | Major business workflow unavailable or severely degraded |
| SEV-3 | Limited workflow degradation with workarounds |
| SEV-4 | Minor performance issue or isolated inefficiency |

Every major performance incident must result in a documented root-cause analysis.

Include:

- Incident timeline.
- Root cause.
- User impact.
- Contributing factors.
- Resolution.
- Preventive actions.

---

# 20. AI AGENT PERFORMANCE ENGINEERING RULES

AI agents working on VeriPass must follow these additional rules.

## Before Optimization

- Inspect existing implementation.
- Understand the complete request flow.
- Inspect database queries.
- Identify existing indexes.
- Review existing performance measurements.
- Understand security and authorization requirements.

## During Optimization

- Do not optimize based on assumptions alone.
- Do not introduce caching without invalidation rules.
- Do not introduce Redis without justification.
- Do not change database schemas unnecessarily.
- Do not bypass authorization.
- Do not remove validation.
- Do not reduce logging in a way that harms observability.
- Do not make unbounded concurrency changes.
- Do not introduce breaking API contracts.

## After Optimization

- Run relevant tests.
- Build affected projects.
- Verify query translation.
- Benchmark where possible.
- Review the complete code diff.
- Report actual measurements.
- Document remaining limitations.

Never claim performance improvements without before-and-after evidence.

---

# 21. DEFINITION OF PERFORMANCE DONE

A performance-related task is complete only when applicable conditions are satisfied.

- [ ] Bottleneck identified.
- [ ] Baseline measurements recorded.
- [ ] Root cause understood.
- [ ] Optimization implemented.
- [ ] Security guarantees preserved.
- [ ] Authorization behavior preserved.
- [ ] Database consistency preserved.
- [ ] Relevant tests passed.
- [ ] Performance benchmark completed where applicable.
- [ ] Before-and-after results documented.
- [ ] Resource impact evaluated.
- [ ] No major regression introduced.
- [ ] Rollback strategy considered.
- [ ] Monitoring requirements updated.

A successful build does not prove performance improvement.

A successful benchmark does not prove production scalability.

A faster endpoint does not justify weaker authorization.

---

# 22. FINAL PERFORMANCE DIRECTIVE

VeriPass must be designed as an enterprise-grade platform with predictable performance and controlled resource consumption.

Every engineer and AI agent must understand that:

- Performance must be measurable.
- Scalability must be demonstrated.
- Database efficiency must be verified.
- Frontend responsiveness must be monitored.
- Resource utilization must be controlled.
- Security must never be weakened for speed.
- Production performance must be supported by evidence.

**Final principle:**

> Build VeriPass for predictable performance, not impressive benchmark numbers. Optimize measured bottlenecks, preserve security boundaries, control resource consumption, and continuously verify system behavior under realistic workloads.
