package carsale;

import org.keycloak.Config;
import org.keycloak.events.EventListenerProvider;
import org.keycloak.events.EventListenerProviderFactory;
import org.keycloak.models.KeycloakSession;
import org.keycloak.models.KeycloakSessionFactory;

public final class RegistrationListenerFactory implements EventListenerProviderFactory {
    @Override
    public String getId() {
        return "carsale-registration";
    }

    @Override
    public EventListenerProvider create(KeycloakSession session) {
        return new RegistrationListener(
                System.getenv("REGISTRATION_REALM"),
                session.getTransactionManager()::enlistAfterCompletion,
                RabbitPublisher::publish);
    }

    @Override
    public void init(Config.Scope config) {}

    @Override
    public void postInit(KeycloakSessionFactory factory) {}

    @Override
    public void close() {}
}
