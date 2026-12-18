FROM mcr.microsoft.com/playwright:v1.56.1-noble
WORKDIR /opt/browser
RUN npm install --ignore-scripts --no-audit --no-fund --omit=dev playwright-core@1.56.1
RUN npm install --ignore-scripts --no-audit --no-fund --omit=dev opencode-linux-x64@1.19.6 \
 && install -m 755 node_modules/opencode-linux-x64/bin/opencode /usr/local/bin/opencode \
 && opencode --version
COPY browser.mjs zen.mjs ./
USER pwuser
ENTRYPOINT ["node", "/opt/browser/browser.mjs"]
