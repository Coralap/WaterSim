using System;
using UnityEngine;
using System.Collections.Generic;
public class ComputeSimManager : MonoBehaviour
{
    public Camera sceneCamera;
    [Header("Compute")]
    [SerializeField]
    private ComputeShader particleComputeShader;
    private ComputeBuffer particleBuffer;
    private ComputeBuffer positionBuffer;

    private ComputeBuffer colorBuffer;

    private ComputeBuffer cellStartsBuffer;

    private ComputeBuffer flatCellBuffer;

    private ComputeBuffer IdToCellBuffer;

    [Header("Constants")]
    [SerializeField]
    private float timeStep= 0.3f;
    [SerializeField]
    private int subSteps= 3;
    [SerializeField]
    private float gravityForce= -9.81f;
    [SerializeField]
    [Range(0f,1f)]
    private float dampingForce = 0.5f;

    private float smoothingRadius=5f;

    [SerializeField]
    private float smoothingRadiusMultiplier= 3f;
    [SerializeField]
    float targetDensity=10f;

    [SerializeField] float nearPreasureMultiplier = 15f;
    [SerializeField]
    float preasureMultiplier=1500f;

    [SerializeField]
    float viscositySigmoid = 0.2f; 

    [SerializeField]
    float viscosityBeta = 0.2f; 
    [Header("Render Settings")]
    [SerializeField]
    float visualRadiusMult=3f;

    [SerializeField]
    float maxSpeed;
    [SerializeField]

    private Material particleMaterial;
    [SerializeField]
    private Mesh particleMesh;
    [SerializeField] private float particleRadius;

    [Header("Area Settings")]
    private float areaWidth;

    private float aeraHeight;

    float blockWidth;  
    float blockHeight;  
    float halfHeight;
    float halfWidth;
    [Range(2, 1048576)] 
    [SerializeField] private int particleCount = 1024;

    private Particle[] particles;
    private Vector3[] positions;
    private Vector4[] colors;

    private int[] cellStartsArray;
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct UInt2
    {
        public uint x;
        public uint y;

        public UInt2(uint x, uint y)
        {
            this.x = x;
            this.y = y;
        }
    }
    private UInt2[] flatCellArray;
    private uint[] IdToCellArray;



    //sorting variables

    ComputeBuffer inputBuffer;
    ComputeBuffer outputBuffer;

    ComputeBuffer[] scanScratchBuffers;
    ComputeBuffer[] scanScannedBuffers;

    ComputeBuffer sumTableBuffer;
    ComputeBuffer sumTableScannedBuffer;

    // Simulation Kernels
    private int densityKernel, gravityKernel, relaxKernel, simKernel, updateCellsKernel, viscosityKernel;
    private int clearCellStartsKernel, findCellStartsKernel, copyKernel;

    //Sorting Kernels
    private int count4BitKernel, scanBlocksKernel, addBlockSumsKernel, scatter4BitKernel;

    // Property IDs
    private int lenID, shiftID, totalGroupsID, scanLenID, particleCountID;



    int groupCount,totalCells;


    void Start()
    {
        aeraHeight = sceneCamera.orthographicSize*2;
        areaWidth = aeraHeight * 16.0f/9.0f;
        //initialize buffers with size of particles.
        particleBuffer = new ComputeBuffer(particleCount,52);
        positionBuffer = new ComputeBuffer(particleCount,12);

        outputBuffer = new ComputeBuffer(particleCount,sizeof(int)*2);
        groupCount = Mathf.CeilToInt((float)particleCount / 64f);

        count4BitKernel = particleComputeShader.FindKernel("Count4Bits");
        scanBlocksKernel = particleComputeShader.FindKernel("ScanBlocks");
        addBlockSumsKernel = particleComputeShader.FindKernel("AddBlockSums");
        scatter4BitKernel = particleComputeShader.FindKernel("Scatter4Bits");

        

        lenID = Shader.PropertyToID("_len");
        shiftID = Shader.PropertyToID("_shift");
        totalGroupsID = Shader.PropertyToID("_totalGroups");
        scanLenID = Shader.PropertyToID("_scanLen");



        int sumTableSize = groupCount * 16;

        sumTableBuffer = new ComputeBuffer(sumTableSize, sizeof(int));
        sumTableScannedBuffer = new ComputeBuffer(sumTableSize, sizeof(int));

        List<ComputeBuffer> scratchList = new List<ComputeBuffer>();
        List<ComputeBuffer> scannedList = new List<ComputeBuffer>();

        int currentSize = sumTableSize;
        while (currentSize > 128)
        {
            int nextSize = Mathf.CeilToInt((float)currentSize / 128f);
            scratchList.Add(new ComputeBuffer(nextSize, sizeof(int)));
            scannedList.Add(new ComputeBuffer(nextSize, sizeof(int)));
            currentSize = nextSize;
        }

        scanScratchBuffers = scratchList.ToArray();
        scanScannedBuffers = scannedList.ToArray();

        colorBuffer = new ComputeBuffer(particleCount,16);

        smoothingRadius = particleRadius*smoothingRadiusMultiplier;

        flatCellBuffer = new ComputeBuffer(particleCount,sizeof(int)*2);
        IdToCellBuffer = new ComputeBuffer(particleCount,sizeof(int));

        int Cellcolumns = Mathf.CeilToInt(areaWidth / smoothingRadius);
        int Cellrows = Mathf.CeilToInt(aeraHeight / smoothingRadius);
        totalCells = Cellcolumns * Cellrows;
        cellStartsBuffer = new ComputeBuffer(totalCells,sizeof(int));

        cellStartsArray = new int[totalCells];


        flatCellArray = new UInt2[particleCount];
        IdToCellArray = new uint[particleCount];


        particleComputeShader.SetInt("_particleCount",particleCount);

halfHeight = aeraHeight / 2;
        halfWidth = areaWidth / 2;
        particles = new Particle[particleCount];
        positions = new Vector3[particleCount];
        colors = new Vector4[particleCount];
        
        int i = 0;

        int halfCount = particleCount / 2;

        int blockColumns = Mathf.CeilToInt(Mathf.Sqrt(halfCount));
        int blockRows = Mathf.CeilToInt((float)halfCount / blockColumns);

        float initialSpacing = particleRadius * 2.1f; 

        float blockWidth = blockColumns * initialSpacing;
        float blockHeight = blockRows * initialSpacing;

        float leftStartX = -halfWidth + particleRadius;
        float rightStartX = halfWidth - blockWidth - particleRadius;
        float startY = -halfHeight + particleRadius;

        for (int p = 0; p < particleCount; p++)
        {
            bool isLeftSide = p < halfCount;
            int localIndex = isLeftSide ? p : p - halfCount;

            int col = localIndex % blockColumns;
            int row = localIndex / blockColumns;

            float posX = (isLeftSide ? leftStartX : rightStartX) + (col * initialSpacing);
            float posY = startY + (row * initialSpacing);

            // random movment
            posX += UnityEngine.Random.Range(-0.02f, 0.02f);
            posY += UnityEngine.Random.Range(-0.02f, 0.02f);

            Vector3 newPos = new Vector3(posX, posY, 0f);

            particles[p] = new Particle
            {
                position = newPos,
                velocity = Vector3.zero,
                density = 0f,
                preasure = 0f,
                nearDensity = 0f,
                nearPreasure = 0f,
                lastPosition = newPos
            };
            positions[p] = particles[p].position;

            uint uIndex = (uint)p;
            flatCellArray[p] = new UInt2(0u, uIndex);
            IdToCellArray[p] = uIndex;
        }
        i = particleCount;
        //handle leftovers
        while (i < particleCount)
        {
            uint uI = (uint)i;
            IdToCellArray[i] = uI;
            flatCellArray[i] = new UInt2(0u, uI);
            particles[i] = particles[0];
            positions[i] = positions[0];
            i++;
        }

        for(int j = 0; j < cellStartsArray.Length; j++)
        {
            cellStartsArray[j] = 0;
        }
        
        //set buffer data and compute kernel id's
        cellStartsBuffer.SetData(cellStartsArray);
        IdToCellBuffer.SetData(IdToCellArray);
        flatCellBuffer.SetData(flatCellArray);

        particleBuffer.SetData(particles);
        positionBuffer.SetData(positions);
        colorBuffer.SetData(colors);

        densityKernel = particleComputeShader.FindKernel("CalculateDensity");

        clearCellStartsKernel = particleComputeShader.FindKernel("ClearCellStarts");
        findCellStartsKernel = particleComputeShader.FindKernel("FindCellStarts");
        copyKernel = particleComputeShader.FindKernel("CopyBuffer");

        gravityKernel = particleComputeShader.FindKernel("ApplyGravity");
        
        relaxKernel = particleComputeShader.FindKernel("DensityRelaxationDisplacement");


        simKernel = particleComputeShader.FindKernel("SimulationStep");

        updateCellsKernel = particleComputeShader.FindKernel("UpdateCells");
        viscosityKernel = particleComputeShader.FindKernel("ApplyViscosity");



        particleComputeShader.SetBuffer(simKernel, "colors", colorBuffer);



        particleComputeShader.SetBuffer(densityKernel, "particles", particleBuffer);
        particleComputeShader.SetBuffer(gravityKernel, "particles", particleBuffer);
        particleComputeShader.SetBuffer(relaxKernel, "particles", particleBuffer);
        particleComputeShader.SetBuffer(simKernel, "particles", particleBuffer);
        particleComputeShader.SetBuffer(viscosityKernel, "particles", particleBuffer);



        particleComputeShader.SetBuffer(densityKernel, "flatCell", flatCellBuffer);
        particleComputeShader.SetBuffer(densityKernel, "IdToCell", IdToCellBuffer);

        particleComputeShader.SetBuffer(relaxKernel, "flatCell", flatCellBuffer);
        particleComputeShader.SetBuffer(relaxKernel, "IdToCell", IdToCellBuffer);

        particleComputeShader.SetBuffer(viscosityKernel, "flatCell", flatCellBuffer);
        particleComputeShader.SetBuffer(viscosityKernel, "IdToCell", IdToCellBuffer);

        particleComputeShader.SetBuffer(simKernel, "positions", positionBuffer);


        particleComputeShader.SetBuffer(updateCellsKernel, "particles", particleBuffer);

       // particleComputeShader.SetBuffer(updateCellsKernel, "positions", positionBuffer);
        particleComputeShader.SetBuffer(updateCellsKernel, "flatCell", flatCellBuffer);
        particleComputeShader.SetBuffer(updateCellsKernel, "IdToCell", IdToCellBuffer);


        particleComputeShader.SetBuffer(clearCellStartsKernel, "cellStarts", cellStartsBuffer);

        particleComputeShader.SetBuffer(findCellStartsKernel, "cellStarts", cellStartsBuffer);
        particleComputeShader.SetBuffer(findCellStartsKernel, "flatCell", flatCellBuffer);

        }

    // Update is called once per frame
    void Update()
    {
    halfHeight = aeraHeight / 2;
    halfWidth = areaWidth / 2;
    int Cellcolumns = Mathf.CeilToInt(areaWidth / smoothingRadius);
    int Cellrows = Mathf.CeilToInt(aeraHeight / smoothingRadius);
    particleComputeShader.SetInt("_gridWidth", Cellcolumns);
    particleComputeShader.SetInt("_gridHeight", Cellrows);
    particleComputeShader.SetFloat("_nearPreasureMultiplier", nearPreasureMultiplier);
        particleComputeShader.SetFloat("_smoothingRadius",smoothingRadius);
        particleComputeShader.SetFloat("_targetDensity",targetDensity);
        particleComputeShader.SetFloat("_viscositySigmoid",viscositySigmoid);
        particleComputeShader.SetFloat("_viscosityBeta",viscosityBeta);
        particleComputeShader.SetFloat("_preasureMultiplier",preasureMultiplier);

        particleComputeShader.SetFloat("_dampingForce",dampingForce);
        particleComputeShader.SetFloat("_gravityForce",gravityForce);
        particleComputeShader.SetFloat("_particleRadius",particleRadius);
        particleComputeShader.SetFloat("_halfHeight",halfHeight);
        particleComputeShader.SetFloat("_halfWidth",halfWidth);
        particleComputeShader.SetInt("_totalCells",totalCells);


        particleComputeShader.SetFloat("_maxSpeed",maxSpeed);


        int groups = Mathf.CeilToInt(particleCount / 64f);


        particleComputeShader.SetBuffer(densityKernel, "cellStarts", cellStartsBuffer);
        particleComputeShader.SetBuffer(relaxKernel, "cellStarts", cellStartsBuffer);
        particleComputeShader.SetBuffer(viscosityKernel, "cellStarts", cellStartsBuffer);
        float subDeltaTime = timeStep / subSteps;
        particleComputeShader.SetFloat("_deltaTime", subDeltaTime);

        for (int step = 0; step < subSteps; step++)
        {
            particleComputeShader.Dispatch(gravityKernel, groups, 1, 1);
            particleComputeShader.Dispatch(viscosityKernel, groups, 1, 1);
            
            particleComputeShader.Dispatch(updateCellsKernel, groups, 1, 1);
            OrganzieCells(); 
            
            particleComputeShader.Dispatch(densityKernel, groups, 1, 1);
            particleComputeShader.Dispatch(relaxKernel, groups, 1, 1);
            particleComputeShader.Dispatch(simKernel, groups, 1, 1);
        }

        particleMaterial.SetBuffer("colorBuffer", colorBuffer);

        particleMaterial.SetBuffer("particleBuffer", positionBuffer);
        particleMaterial.SetFloat("_Radius", particleRadius*visualRadiusMult);
        Bounds simulationBounds = new Bounds(Vector3.zero, new Vector3(areaWidth, aeraHeight, 10f));
        Graphics.DrawMeshInstancedProcedural(particleMesh, 0, particleMaterial, simulationBounds, particleCount);
        

    }
    void OrganzieCells()
    {
        ComputeBuffer currentInput = flatCellBuffer;
        ComputeBuffer currentOutput = outputBuffer;

        particleComputeShader.SetInt(lenID, particleCount);
        particleComputeShader.SetInt(totalGroupsID, groupCount);
        particleComputeShader.SetInt("_particleCount", particleCount);
        int sumTableSize = groupCount * 16;

        for (int shift = 0; shift < 32; shift += 4)
        {
            particleComputeShader.SetInt(shiftID, shift);

            // Count
            particleComputeShader.SetBuffer(count4BitKernel, "InputArr", currentInput);
            particleComputeShader.SetBuffer(count4BitKernel, "SumTable", sumTableBuffer);
            particleComputeShader.Dispatch(count4BitKernel, groupCount, 1, 1);

            // Scan
            HierarchicalScan(sumTableBuffer, sumTableScannedBuffer, sumTableSize);

            // Scatter
            particleComputeShader.SetBuffer(scatter4BitKernel, "InputArr", currentInput);
            particleComputeShader.SetBuffer(scatter4BitKernel, "OutputArr", currentOutput);
            particleComputeShader.SetBuffer(scatter4BitKernel, "SumTable", sumTableScannedBuffer);
            particleComputeShader.Dispatch(scatter4BitKernel, groupCount, 1, 1);

            // Swap buffers
            (currentOutput, currentInput) = (currentInput, currentOutput);
        }

        int clearGroups = Mathf.CeilToInt((float)totalCells / 256f);
        clearGroups = Mathf.Min(clearGroups, 65535);
        particleComputeShader.SetInt("_clearGroupCount", clearGroups);
        particleComputeShader.Dispatch(clearCellStartsKernel, clearGroups, 1, 1);

        int findGroups = Mathf.CeilToInt((float)particleCount / 64f);
        particleComputeShader.Dispatch(findCellStartsKernel, findGroups, 1, 1);
    }



    void OnDestroy()
    {
        particleBuffer?.Dispose();
        colorBuffer?.Dispose(); 
        positionBuffer?.Dispose();

        IdToCellBuffer?.Dispose();
        flatCellBuffer?.Dispose();
        cellStartsBuffer?.Dispose();
        outputBuffer?.Dispose();

        sumTableBuffer?.Dispose();
        sumTableScannedBuffer?.Dispose();

        if (scanScratchBuffers != null)
        {
            foreach (var b in scanScratchBuffers) b?.Dispose();
        }
        if (scanScannedBuffers != null)
        {
            foreach (var b in scanScannedBuffers) b?.Dispose();
        }
    }

    private void OnValidate()
    {
        particleCount = Mathf.ClosestPowerOfTwo(particleCount);
    }



    void HierarchicalScan(ComputeBuffer inputBuffer, ComputeBuffer outputBuffer, int length)
    {
        int levels = scanScratchBuffers.Length;

        for (int i = 0; i < levels; i++)
        {
            ComputeBuffer currentIn = (i == 0) ? inputBuffer : scanScratchBuffers[i - 1];
            ComputeBuffer currentOut = (i == 0) ? outputBuffer : scanScannedBuffers[i - 1];
            ComputeBuffer nextBlockSums = scanScratchBuffers[i];

            int currentLen = (i == 0) ? length : scanScratchBuffers[i - 1].count;
            int blocks = Mathf.CeilToInt((float)currentLen / 128f);

            particleComputeShader.SetInt(scanLenID, currentLen);
            particleComputeShader.SetBuffer(scanBlocksKernel, "ScanInput", currentIn);
            particleComputeShader.SetBuffer(scanBlocksKernel, "ScanOutput", currentOut);
            particleComputeShader.SetBuffer(scanBlocksKernel, "BlockSumsOutput", nextBlockSums);
            particleComputeShader.Dispatch(scanBlocksKernel, blocks, 1, 1);
        }

        if (levels > 0)
        {
            ComputeBuffer apexIn = scanScratchBuffers[levels - 1];
            ComputeBuffer apexOut = scanScannedBuffers[levels - 1];
            int apexLen = apexIn.count;

            particleComputeShader.SetInt(scanLenID, apexLen);
            particleComputeShader.SetBuffer(scanBlocksKernel, "ScanInput", apexIn);
            particleComputeShader.SetBuffer(scanBlocksKernel, "ScanOutput", apexOut);
            particleComputeShader.SetBuffer(scanBlocksKernel, "BlockSumsOutput", apexOut);
            particleComputeShader.Dispatch(scanBlocksKernel,1, 1, 1);
        }
        else
        {
            particleComputeShader.SetInt(scanLenID, length);
            particleComputeShader.SetBuffer(scanBlocksKernel, "ScanInput", inputBuffer);
            particleComputeShader.SetBuffer(scanBlocksKernel, "ScanOutput", outputBuffer);
            particleComputeShader.SetBuffer(scanBlocksKernel, "BlockSumsOutput", outputBuffer);
            particleComputeShader.Dispatch(scanBlocksKernel,1, 1, 1);
            return;
        }

        for (int i = levels - 1; i >= 0; i--)
        {
            ComputeBuffer currentOut = (i == 0) ? outputBuffer : scanScannedBuffers[i - 1];
            ComputeBuffer scannedBlockSums = scanScannedBuffers[i];

            int targetLen = (i == 0) ? length : scanScratchBuffers[i - 1].count;
            int blocks = Mathf.CeilToInt((float)targetLen / 128f);

            particleComputeShader.SetInt(scanLenID, targetLen);
            particleComputeShader.SetBuffer(addBlockSumsKernel, "ScanOutput", currentOut);
            particleComputeShader.SetBuffer(addBlockSumsKernel, "BlockSumsInput", scannedBlockSums);
            particleComputeShader.Dispatch(addBlockSumsKernel, blocks, 1, 1);
        }
    }

}