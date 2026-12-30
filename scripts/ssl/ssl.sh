#!/usr/bin/env bash
# Generates the sample CA, server key store (server.jks), trust store (trust.jks) and thin client certificate
# (thin-client-cert.pfx), password 123456, in this directory. Copy the results to src/AspNetCore.IgniteServer/config.
# For a set of your own, put the host names that clients connect to in server_key.cnf (DNS.1, DNS.2, ...) first, and let
# the clients trust ca.crt. The user of the server (1001 in the image) must be able to read the three files, and only
# you can read thin-client-cert.pfx at first (docs/configuration.md, Examples). A second run renews the certificates and
# keeps the CA: the nodes of a running cluster would refuse each other with a new one (delete ca.key to make one). Needs
# openssl and keytool (of a JDK or JRE).
#   scripts/ssl/ssl.sh
set -euo pipefail

# the *.cnf, index.txt and serial files are resolved relative to the current directory
cd "$(dirname "${BASH_SOURCE[0]}")"

rm -f -- *.jks *.attr
# what openssl ca keeps: the certificates it issued, and the next serial number
touch index.txt
[[ -f serial ]] || echo 1000 > serial
if [[ ! -f ca.key || ! -f ca.crt ]]; then
  openssl genrsa -out ca.key 2048
  openssl req -x509 -new -nodes -key ca.key -out ca.crt -sha256 -days 3650 -config ca_key.cnf
fi
keytool -deststorepass 123456 -noprompt -import -v -trustcacerts -file ca.crt -alias certificateauthority -keystore trust.jks

openssl genrsa -out server.key 2048
openssl req -key server.key -new -out server.csr -config server_key.cnf
openssl ca -batch -config ca.cnf -out server.crt -infiles server.csr
cat server.key server.crt ca.crt > server.pem
openssl pkcs12 -export -inkey server.key -in server.pem -name server -out server.pfx -passin pass:123456 -passout pass:123456
keytool -importkeystore -srckeystore server.pfx -srcstoretype pkcs12 -srcstorepass 123456 -destkeystore server.jks -deststoretype jks -deststorepass 123456

openssl genrsa -out client.key 2048
openssl req -key client.key -new -out client.csr -config client_key.cnf
openssl ca -batch -config ca.cnf -out client.crt -infiles client.csr
cat client.key client.crt ca.crt > client.pem
openssl pkcs12 -export -inkey client.key -in client.pem -name client -out thin-client-cert.pfx -passin pass:123456 -passout pass:123456
