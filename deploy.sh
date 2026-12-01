#!/bin/bash
scp docker-compose.production.yml server.vpn:compose/zonnewijzer-finance/
ssh server.vpn "cd compose/zonnewijzer-finance; ./update-and-restart.sh"