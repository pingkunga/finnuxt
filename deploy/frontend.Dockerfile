# Build context: ../frontend
FROM oven/bun:1 AS build
WORKDIR /app

COPY package.json bun.lock ./
RUN bun install --frozen-lockfile

COPY . .
# "/" = same origin: nginx proxies /api/ to the backend, so the browser never needs CORS.
ENV NUXT_PUBLIC_API_BASE=/
RUN bunx nuxt generate

FROM nginx:alpine AS final
# "deploy" is a named build context (see docker-compose.yml) pointing at this folder.
COPY --from=deploy nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/.output/public /usr/share/nginx/html
EXPOSE 80
