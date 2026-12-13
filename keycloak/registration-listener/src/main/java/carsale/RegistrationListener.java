package carsale;

import java.time.Instant;
import java.util.UUID;
import java.util.function.Consumer;
import java.util.logging.Logger;
import org.keycloak.events.Event;
import org.keycloak.events.EventListenerProvider;
import org.keycloak.events.EventType;
import org.keycloak.events.admin.AdminEvent;
import org.keycloak.models.AbstractKeycloakTransaction;
import org.keycloak.models.KeycloakTransaction;
import org.keycloak.util.JsonSerialization;

final class RegistrationListener implements EventListenerProvider {
    private static final Logger LOG = Logger.getLogger(RegistrationListener.class.getName());

    interface Publisher {
        void publish(byte[] body) throws Exception;
    }

    record Registration(UUID eventId, int schemaVersion, String occurredAt,
                        String realm, String type, UUID keycloakUserId) {}

    private final String realm;
    private final Consumer<KeycloakTransaction> afterCompletion;
    private final Publisher publisher;

    RegistrationListener(String realm, Consumer<KeycloakTransaction> afterCompletion, Publisher publisher) {
        this.realm = realm;
        this.afterCompletion = afterCompletion;
        this.publisher = publisher;
    }

    @Override
    public void onEvent(Event event) {
        if (event.getType() != EventType.REGISTER || event.getError() != null
                || realm == null || !realm.equals(event.getRealmName())) {
            return;
        }

        // Snapshot only the contract fields. Keycloak may reuse the event before commit.
        UUID eventId = UUID.fromString(event.getId());
        String userId = event.getUserId();
        String occurredAt = Instant.ofEpochMilli(event.getTime()).toString();
        afterCompletion.accept(new AbstractKeycloakTransaction() {
            @Override
            protected void commitImpl() {
                try {
                    Registration registration = new Registration(
                            eventId, 1, occurredAt, realm, "REGISTER", UUID.fromString(userId));
                    publisher.publish(JsonSerialization.writeValueAsBytes(registration));
                } catch (Exception failure) {
                    if (failure instanceof InterruptedException) {
                        Thread.currentThread().interrupt();
                    }
                    // Broker exceptions can contain credentials. Log only the failure category.
                    LOG.warning("Registration publication failed for event " + eventId
                            + " (" + failure.getClass().getSimpleName() + ")");
                }
            }

            @Override
            protected void rollbackImpl() {}
        });
    }

    @Override
    public void onEvent(AdminEvent event, boolean includeRepresentation) {}

    @Override
    public void close() {}
}
