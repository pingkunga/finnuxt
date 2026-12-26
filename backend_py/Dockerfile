# Build context: ../backend_py   (Python numpy/scipy sidecar for the risk page; internal network only)
FROM python:3.12-slim
WORKDIR /app
COPY requirements-service.txt ./
RUN pip install --no-cache-dir -r requirements-service.txt
COPY quant_py/ quant_py/
COPY service/ service/
ENV PORT=8000 PYTHONUNBUFFERED=1
EXPOSE 8000
USER 10001
CMD ["python", "service/app.py"]
