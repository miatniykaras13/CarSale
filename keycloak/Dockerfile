FROM registry.access.redhat.com/ubi9 AS ubi-micro-build
RUN mkdir -p /mnt/rootfs

RUN dnf install --installroot /mnt/rootfs curl --releasever 9 --setopt install_weak_deps=false --nodocs -y && \
    dnf --installroot /mnt/rootfs clean all && \
    rpm --root /mnt/rootfs -e --nodeps setup

FROM maven:3.9-eclipse-temurin-21 AS listener
WORKDIR /listener
COPY keycloak/registration-listener/pom.xml .
COPY keycloak/registration-listener/src src
RUN --mount=type=cache,target=/root/.m2 mvn -B -ntp package && \
    cp /root/.m2/repository/com/rabbitmq/amqp-client/*/amqp-client-*.jar target/

FROM quay.io/keycloak/keycloak:26.0.0
COPY --from=ubi-micro-build /mnt/rootfs /
COPY --from=listener /listener/target/*.jar /opt/keycloak/providers/

USER keycloak
