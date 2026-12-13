package carsale;

import static org.junit.jupiter.api.Assertions.*;

import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.UUID;
import org.junit.jupiter.api.Test;
import org.keycloak.events.Event;
import org.keycloak.events.EventType;
import org.keycloak.events.admin.AdminEvent;
import org.keycloak.models.KeycloakTransaction;
import org.keycloak.util.JsonSerialization;

class RegistrationListenerTest {
    private final List<KeycloakTransaction> transactions = new ArrayList<>();
    private final List<byte[]> messages = new ArrayList<>();
    private final RegistrationListener listener =
            new RegistrationListener("carsale", transactions::add, messages::add);

    private Event registration() {
        Event event = new Event();
        event.setId(UUID.randomUUID().toString());
        event.setType(EventType.REGISTER);
        event.setTime(1772611200000L);
        event.setRealmName("carsale");
        event.setUserId(UUID.randomUUID().toString());
        event.setDetails(Map.of("token", "never-send", "phoneNumber", "+123456"));
        return event;
    }

    @Test
    void publishesOnlyTheRegistrationContractAfterCommit() throws IOException {
        Event event = registration();
        String account = event.getUserId();
        listener.onEvent(event);
        event.setUserId(null);
        assertTrue(messages.isEmpty());
        KeycloakTransaction transaction = transactions.getFirst();
        transaction.begin();
        transaction.commit();

        assertEquals(1, messages.size());
        var body = JsonSerialization.mapper.readTree(messages.getFirst());
        assertEquals(6, body.size());
        assertEquals(event.getId(), body.get("eventId").textValue());
        assertEquals(1, body.get("schemaVersion").intValue());
        assertEquals("2026-03-04T08:00:00Z", body.get("occurredAt").textValue());
        assertEquals("carsale", body.get("realm").textValue());
        assertEquals("REGISTER", body.get("type").textValue());
        assertEquals(account, body.get("keycloakUserId").textValue());
    }

    @Test
    void ignoresOtherRealmsErrorsLoginsAndAdminEvents() {
        Event event = registration();
        event.setRealmName("other");
        listener.onEvent(event);
        event = registration();
        event.setError("invalid");
        listener.onEvent(event);
        event = registration();
        event.setType(EventType.LOGIN);
        listener.onEvent(event);
        listener.onEvent(new AdminEvent(), true);
        assertTrue(transactions.isEmpty());
        assertTrue(messages.isEmpty());
    }

    @Test
    void skipsRolledBackRegistrations() {
        listener.onEvent(registration());
        KeycloakTransaction transaction = transactions.getFirst();
        transaction.begin();
        transaction.rollback();
        assertTrue(messages.isEmpty());
    }

    @Test
    void brokerFailureDoesNotFailRegistration() {
        var unavailable = new RegistrationListener("carsale", transactions::add, body -> {
            messages.add(body);
            throw new IOException("test-secret");
        });
        unavailable.onEvent(registration());
        KeycloakTransaction transaction = transactions.getFirst();
        transaction.begin();
        assertDoesNotThrow(transaction::commit);
        assertEquals(1, messages.size());
    }
}
