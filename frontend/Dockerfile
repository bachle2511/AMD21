FROM node:22-alpine AS build
WORKDIR /app
COPY package*.json ./
RUN npm install
COPY . .
RUN npm run lint && npm run build

FROM nginx:1.27-alpine AS runtime
ENV POLLPULSE_API_UPSTREAM=http://api:8080 \
    POLLPULSE_API_CA=/etc/ssl/certs/ca-certificates.crt \
    NGINX_ENVSUBST_FILTER=^POLLPULSE_API_
COPY nginx.conf /etc/nginx/templates/default.conf.template
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
