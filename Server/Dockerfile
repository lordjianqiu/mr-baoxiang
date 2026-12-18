FROM node:24-bookworm-slim
WORKDIR /app
COPY --chown=node:node server.mjs auction.mjs intel.mjs wallet.mjs catalog.json ./
RUN install -d -o node -g node /data && touch /data/.keep
USER node
ENV NODE_ENV=production AUCTION_HOST=0.0.0.0 AUCTION_PORT=8787 AUCTION_DB=/data/auction.sqlite
EXPOSE 8787
HEALTHCHECK --interval=20s --timeout=5s --start-period=5s --retries=3 CMD ["node", "-e", "fetch('http://127.0.0.1:8787/health').then(r => process.exit(r.ok ? 0 : 1), () => process.exit(1))"]
CMD ["node", "server.mjs"]
