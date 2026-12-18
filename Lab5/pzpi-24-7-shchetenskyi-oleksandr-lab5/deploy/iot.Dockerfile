# IoT-клієнт у контейнері: симулятор пристрою з моделлю басейну.
FROM debian:bookworm-slim AS build
RUN apt-get update && apt-get install -y --no-install-recommends g++ make \
    && rm -rf /var/lib/apt/lists/*
COPY firmware/ /src/
RUN make -C /src sim

FROM debian:bookworm-slim
RUN useradd --system --uid 10001 --home /data iot \
    && mkdir -p /data /run/iot && chown iot /data /run/iot
COPY --from=build /src/build/aqua_sim /usr/local/bin/aqua_sim
COPY deploy/iot-entrypoint.sh /usr/local/bin/iot-entrypoint.sh
USER iot
VOLUME /data
ENTRYPOINT ["sh", "/usr/local/bin/iot-entrypoint.sh"]
