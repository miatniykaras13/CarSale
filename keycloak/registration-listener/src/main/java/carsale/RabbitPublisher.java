package carsale;

import com.rabbitmq.client.AMQP;
import com.rabbitmq.client.Channel;
import com.rabbitmq.client.Connection;
import com.rabbitmq.client.ConnectionFactory;
import java.io.IOException;
import java.util.concurrent.TimeoutException;
import java.util.concurrent.atomic.AtomicBoolean;

final class RabbitPublisher {
    private static final int TIMEOUT_MS = 3000;

    static void publish(byte[] body) throws IOException, TimeoutException, InterruptedException {
        String queue = System.getenv("REGISTRATION_QUEUE");
        ConnectionFactory factory = new ConnectionFactory();
        factory.setHost(System.getenv("RABBITMQ_HOST"));
        factory.setUsername(System.getenv("RABBITMQ_USER"));
        factory.setPassword(System.getenv("RABBITMQ_PASSWORD"));
        factory.setAutomaticRecoveryEnabled(false);
        factory.setConnectionTimeout(TIMEOUT_MS);
        factory.setHandshakeTimeout(TIMEOUT_MS);
        factory.setChannelRpcTimeout(TIMEOUT_MS);

        Connection connection = factory.newConnection();
        try {
            Channel channel = connection.createChannel();
            channel.queueDeclare(queue, true, false, false, null);
            channel.confirmSelect();
            // The broker returns unroutable mandatory messages before confirming them.
            AtomicBoolean returned = new AtomicBoolean();
            channel.addReturnListener(message -> returned.set(true));
            AMQP.BasicProperties properties = new AMQP.BasicProperties.Builder()
                    .contentType("application/json").deliveryMode(2).build();
            channel.basicPublish("", queue, true, properties, body);
            if (!channel.waitForConfirms(TIMEOUT_MS) || returned.get()) {
                throw new IOException("Registration was not routed and confirmed");
            }
        } finally {
            connection.abort(TIMEOUT_MS);
        }
    }
}
