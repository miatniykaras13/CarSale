# Create profiles from Keycloak registrations

**Issue** · [CarSale #68](https://github.com/miatniykaras13/CarSale/issues/68)

**Status** · Draft

## User scenarios and testing

### Open a profile after self-registration (P1)

A person who registers in the `carsale` realm can open their marketplace profile without a separate creation request.

**Independent check** · Start a fresh Compose stack using the documented prerequisites. Register through Keycloak, sign in and call `GET /api/profiles/me` through the gateway.

- **Given** a missing or malformed phone number, **when** the user submits the registration form, **then** Keycloak requests a valid number and publishes no successful registration.
- **Given** a successful registration, **when** delivery completes, **then** the request returns `200` with a new local profile ID, the account's username, email, first and last names, the supplied phone number and no picture. The stored `KeycloakId` matches the token's `sub`.
- **Given** delivery is pending, **when** the user reads their profile, **then** the existing `404` response is allowed. Reading the profile never creates it.
- **Given** a user has edited their profile, **when** the registration is delivered again, **then** the local ID, fields, photo, ad snapshots and audit data remain unchanged.

### Resume processing after a consumer outage (P1)

Once RabbitMQ accepts a registration, Profile Service can finish processing it after a temporary outage without operator intervention.

**Independent check** · Interrupt the consumer, the profile database and access from Profile Service to the Keycloak Admin API separately. Keep self-registration and RabbitMQ available. Verify automatic processing when each dependency recovers.

- **Given** RabbitMQ accepted a registration while the consumer was stopped, **when** the consumer resumes, **then** it creates the missing profile automatically.
- **Given** PostgreSQL or the Keycloak Admin API becomes unavailable during processing, **when** short retries run out, **then** Profile Service pauses registration consumption. RabbitMQ retains both unfinished and newly arriving registrations.
- **Given** the outage outlasts several dependency checks, **when** both dependencies are available again, **then** processing resumes automatically, including registrations already in flight when the outage began. No operator replay is required.

### Edge cases

- If RabbitMQ never receives the message, Keycloak still completes registration and reports the publication failure. The account may remain without a profile until a separate recovery mechanism is available.
- Failed or rolled-back registrations, logins, admin-created accounts, service accounts and other realms produce no profiles.
- A malformed registration, unknown schema version, missing account, invalid profile data or username owned by another account produces an inspectable error. A subsequent valid registration still succeeds.
- If processing stops after the database commit and before acknowledgement, redelivery succeeds without another write.

## Requirements

### Functional requirements

- **FR-001** · Package a Keycloak 26.0.0 `EventListenerProvider` in the Compose image. Publish only successful `REGISTER` events for the configured realm after transaction commit. A broker outage must allow registration to finish.
- **FR-002** · Publish persistent JSON messages to a durable RabbitMQ queue. Detect unroutable and unconfirmed sends. Include only the fields in the contract below. Keep credentials, passwords, tokens and raw Keycloak payloads out of messages, errors and logs.
- **FR-003** · Profile Service checks the event type and realm before any account lookup. Ignore unrelated events. For a valid registration with no existing profile, read the account through the Keycloak Admin API using the configured realm. Initialize the profile from the username, email, first name, last name and single value in `attributes.phoneNumber`. Treat a missing or invalid phone as an isolated data error.
- **FR-004** · Use the existing PostgreSQL unique index on `KeycloakId`. Concurrent inserts for the same account must converge on the existing row without updates, even for different event IDs. A username conflict alone must never count as successful delivery.
- **FR-005** · Configure the Keycloak user profile in Compose to require one `phoneNumber` on self-registration. Accept a leading `+` followed by 6–15 digits, starting with a nonzero digit. Keep the number out of RabbitMQ messages. After creation, Profile Service owns the current number. Edits through `PUT /api/profiles/me` stay local for this field. Keycloak changes and registration replays must never replace it. Preserve the existing required phone field in storage and the REST API.
- **FR-006** · Acknowledge a registration only after commit, confirmed duplicate handling or durable transfer to the error queue. Retry transient failures three times after the first attempt. Route permanent failures directly to the error queue with a safe reason and available identifiers. Document how to inspect and replay failures.
- **FR-006a** · After short retries fail during a confirmed outage of PostgreSQL or the Keycloak Admin API, pause only the registration endpoint. Keep unfinished deliveries recoverable in RabbitMQ across consumer restarts. Check dependency availability periodically without consuming more registrations. Resume automatically once both dependencies are available. An outage alone must never move a registration to the error queue.
- **FR-006b** · A failure specific to one account must never pause the endpoint. Route isolated read failures that exhaust retries to the error queue.
- **FR-007** · On first startup, Keycloak creates the `carsale` realm from [realm-export.json](../../keycloak/realm/realm-export.json) with the registration listener enabled and the phone field required. Docker Compose supplies the broker and Profile Service settings. The registration queue and bindings are ready without interactive setup.

### Key entities

| Entity | Contract |
| --- | --- |
| Registration v1 | `eventId` (nonempty UUID), `schemaVersion` (integer `1`), `occurredAt` (UTC ISO 8601), `realm` (realm name), `type` (`REGISTER`), `keycloakUserId` (nonempty UUID). |
| Account | Keycloak owns the identity. The account ID matches the authenticated user's `sub`. |
| User profile | Profile Service generates the local ID. The Keycloak user ID identifies the same account across retries and replays in the configured realm. |

## Success criteria

- **SC-001** · Start Compose with no existing `carsale` realm. Once the stack is healthy, a real self-registration produces exactly one matching profile within 30 seconds without manual configuration.
- **SC-002** · Integration tests using RabbitMQ and PostgreSQL cover parallel delivery, replay after edits, distinct event IDs for one account and username conflicts. No test creates duplicate rows or changes an existing profile.
- **SC-003** · Tests demonstrate that excluded events create zero profiles, invalid registrations reach the error queue, and the next valid registration succeeds. Inspect payloads and logs for test credentials and tokens.
- **SC-004** · Stop RabbitMQ and register a user. Verify that Keycloak completes registration and that the listener reports the publishing failure without logging credentials or profile fields.
- **SC-005** · Interrupt PostgreSQL during an active delivery, enqueue more valid registrations than the consumer can fetch at once and keep the outage through several checks. Test both with and without a consumer restart. After recovery, verify one profile per account, zero outage-related error messages and no manual replay. Repeat with the Keycloak Admin API unavailable.
- **SC-006** · Test registration with a missing, malformed and valid phone number. For the valid case, verify the number through `GET /api/profiles/me`, change it through `PUT /api/profiles/me` and replay the registration. Verify that the profile retains the edited number and Keycloak retains the original. Confirm that existing seeded users can still sign in.

## Scope and assumptions

- **In scope** · Self-registration with a required phone number, asynchronous profile creation, bounded retries, automatic recovery after broker acceptance, error queue handling, integration tests and setup documentation.
- **Deferred to [#118](https://github.com/miatniykaras13/CarSale/issues/118)** · Reconciliation of missing profiles after publication failures, including Keycloak event retention and history queries.
- **Excluded phone features** · SMS verification and synchronization of phone edits between Profile Service and Keycloak.
- **Out of scope** · Updating existing Keycloak realms, account update and deletion events, automatic backfill of earlier accounts, changes to Ad Service consumers ([#91](https://github.com/miatniykaras13/CarSale/issues/91)) and general Compose portability ([#71](https://github.com/miatniykaras13/CarSale/issues/71)).
- **Assumptions** · The existing Profile Service client can read users. The 30-second target applies to the healthy local stack.

## References

- [Keycloak 26.0.0 user profile configuration](https://github.com/keycloak/keycloak/blob/26.0.0/docs/documentation/server_admin/topics/users/user-profile.adoc)
- [Keycloak 26.0.0 listener transaction semantics](https://github.com/keycloak/keycloak/blob/26.0.0/server-spi-private/src/main/java/org/keycloak/events/EventListenerProvider.java)
- [Profile identity and editable fields](../agents/profile-service/DOMAIN.md)
