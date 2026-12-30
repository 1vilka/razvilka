#!/bin/sh
# И первая установка, и обновление: служба перезапускается уже новой, VPN она вернёт сама
systemctl daemon-reload || exit 0
systemctl enable razvilka.service
systemctl restart razvilka.service
exit 0
