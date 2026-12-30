#!/bin/sh
# При обновлении службу не трогаем. deb передаёт upgrade, rpm — 1
case "$1" in upgrade|failed-upgrade|1) exit 0 ;; esac
systemctl disable --now razvilka.service
exit 0
