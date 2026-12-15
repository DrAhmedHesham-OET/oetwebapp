FROM mcr.microsoft.com/playwright:v1.56.1-noble
WORKDIR /opt/browser
RUN npm install --ignore-scripts --no-audit --no-fund --omit=dev playwright-core@1.56.1
COPY browser.mjs ./
USER pwuser
ENTRYPOINT ["node", "/opt/browser/browser.mjs"]
